#version 450
#extension GL_EXT_shader_explicit_arithmetic_types_int64 : require

#ifndef RT2_S_EARLY_REJECTION
#define RT2_S_EARLY_REJECTION 0
#endif

layout(local_size_x = 64, local_size_y = 1, local_size_z = 1) in;

// Pool positions are uint indexes. Only authored wildcards may skip checking;
// missing identities use 0xfffffffe and cannot equal a valid draw position.
const uint INVALID_ID = 0xffffffffu;
const uint SEEDS_PER_INVOCATION = 8u;
const uint CANDIDATES_PER_WORKGROUP = 64u * SEEDS_PER_INVOCATION;

// [0..1] batch base, [2] batch candidate count, [3] input count,
// [4] input mode (0 dense, 1 compact ABI1), [5] output capacity.
layout(set = 0, binding = 0, std430) readonly restrict buffer BatchMetaBuffer { uint values[]; } batch_meta;
layout(set = 0, binding = 1, std430) readonly restrict buffer CompactInputBuffer { uint values[]; } compact_input;
layout(set = 0, binding = 2, std430) readonly restrict buffer MerchantPlanBuffer { uint values[]; } merchant_plan_buffer;
layout(set = 0, binding = 3, std430) readonly restrict buffer MerchantTargetBuffer { uint ids[]; } merchant_target_buffer;
// [0] magic, [1] ABI, [2] output count, [3] overflow, [4] processed, [5] plan tag.
layout(set = 0, binding = 4, std430) restrict buffer OutputHeaderBuffer { uint values[]; } output_header;
layout(set = 0, binding = 5, std430) restrict buffer CompactOutputBuffer { uint values[]; } compact_output;
#ifdef RT2_S_STABLE_ORDERED_COMPACTION
// One uint carries the eight keep bits owned by one Carry8 invocation.
layout(set = 0, binding = 6, std430) restrict buffer KeepMaskBuffer { uint values[]; } keep_masks;
// One count covers the 64 Carry8 invocations / 512 candidates in a workgroup.
layout(set = 0, binding = 7, std430) restrict buffer BlockCountBuffer { uint values[]; } block_counts;
shared uint stable_invocation_counts[64];
#endif

uint64_t s0;
uint64_t s1;
uint64_t s2;
uint64_t s3;

/*__RT2_XOSHIRO_ROTATE45__*/
uint64_t make_u64(uint low, uint high) { return uint64_t(low) | (uint64_t(high) << 32u); }
uint64_t rotl64(uint64_t value, uint amount) { return (value << amount) | (value >> (64u - amount)); }
uint64_t splitmix_next(inout uint64_t state) {
    state += make_u64(0x7f4a7c15u, 0x9e3779b9u);
    uint64_t value = state;
    value = (value ^ (value >> 30u)) * make_u64(0x1ce4e5b9u, 0xbf58476du);
    value = (value ^ (value >> 27u)) * make_u64(0x133111ebu, 0x94d049bbu);
    return value ^ (value >> 31u);
}
void rng_initialize(uint64_t seed) {
    uint64_t state = seed;
    s0 = splitmix_next(state); s1 = splitmix_next(state); s2 = splitmix_next(state); s3 = splitmix_next(state);
}
uint64_t next_u64() {
    uint64_t result = rotl64(s1 * uint64_t(5u), 7u) * uint64_t(9u);
    uint64_t temporary = s1 << 17u;
    s2 ^= s0; s3 ^= s1; s1 ^= s2; s0 ^= s3; s2 ^= temporary; s3 = rt2_rotate_left45_split32(s3);
    return result;
}
void consume_rng() {
    uint64_t temporary = s1 << 17u;
    s2 ^= s0; s3 ^= s1; s1 ^= s2; s0 ^= s3; s2 ^= temporary; s3 = rt2_rotate_left45_split32(s3);
}
#ifdef RT2_S_PAIR_BURN
void consume_rng_pair() {
    // Compose the xoshiro state transition twice before updating the words.
    uint64_t b = s1, c = s2, d = s3;
    uint64_t a_xor_d = s0 ^ d, b_xor_d = b ^ d, c_xor_a = c ^ s0;
    uint64_t rotated = rt2_rotate_left45_split32(b_xor_d);
    s0 = c ^ d ^ rotated;
    s1 = a_xor_d ^ (b << 17u);
    s2 = c ^ b_xor_d ^ (c_xor_a << 17u);
    s3 = rt2_rotate_left45_split32(rotated ^ b ^ c_xor_a);
}
void consume_observation_gap(uint gap) {
    for (uint pair = 0u; pair < (gap >> 1u); ++pair) consume_rng_pair();
    if ((gap & 1u) != 0u) consume_rng();
}
#endif
uint next_int(uint bound) {
    // Owner-approved Family Fast primitive: floor((NextUInt64 >> 11) * bound / 2^53).
    // Production Exact remains responsible for the game's binary64 round-to-nearest behavior.
    uint64_t mantissa = next_u64() >> 11u;
    uint mantissa_low = uint(mantissa);
    uint mantissa_high = uint(mantissa >> 32u);
    uint64_t low_product = uint64_t(mantissa_low) * uint64_t(bound);
    uint64_t upper_limb = uint64_t(mantissa_high) * uint64_t(bound) + (low_product >> 32u);
    return uint(upper_limb >> 21u);
}

/*__RT2_VISIBLE_SEED_ROOT_HASH__*/

#ifdef RT2_S_ABSOLUTE_OBSERVATIONS
// Header: observation count, player slot and Shops hash. Each observation
// supplies its gap from the previous observed draw and the bound of this draw.
// Its predicate uses the first raw index for each identity in the original pool.
bool evaluate_merchant_colorless(uint64_t root) {
    uint observation_count = merchant_plan_buffer.values[0u];
    if (observation_count == 0u) return true;
    uint player_slot = merchant_plan_buffer.values[1u];
    uint64_t shops_hash = make_u64(merchant_plan_buffer.values[2u], merchant_plan_buffer.values[3u]);
    rng_initialize(root + uint64_t(player_slot) + shops_hash);
#ifdef RT2_S_OBSERVATION_SEQUENCES
    uint history[10];
#endif
#ifdef RT2_S_SINGLE_OBSERVATION_GAP
    const uint observation = 4u;
#ifdef RT2_S_PAIR_BURN
    consume_observation_gap(RT2_S_SINGLE_OBSERVATION_GAP);
#else
    for (uint burn = 0u; burn < RT2_S_SINGLE_OBSERVATION_GAP; ++burn) consume_rng();
#endif
#else
    for (uint index = 0u; index < observation_count; ++index) {
        uint observation = 4u + index * 8u;
        uint gap = merchant_plan_buffer.values[observation];
#ifdef RT2_S_PAIR_BURN
        consume_observation_gap(gap);
#else
        for (uint burn = 0u; burn < gap; ++burn) consume_rng();
#endif
#endif
#ifdef RT2_S_SINGLE_INDEX_SHIFT
        uint actual = uint(next_u64() >> RT2_S_SINGLE_INDEX_SHIFT);
#else
        uint actual = next_int(merchant_plan_buffer.values[observation + 1u]);
#endif
#ifdef RT2_S_OBSERVATION_CANONICAL
        uint canonical = merchant_plan_buffer.values[observation + 3u];
        if (canonical != INVALID_ID) actual = merchant_target_buffer.ids[canonical + actual];
#endif
        uint fixed_target = merchant_target_buffer.ids[merchant_plan_buffer.values[observation + 2u]];
        if (fixed_target != INVALID_ID && actual != fixed_target) return false;
#ifdef RT2_S_OBSERVATION_SEQUENCES
        uint history_index = merchant_plan_buffer.values[observation + 4u];
        uint merchant = merchant_plan_buffer.values[observation + 5u];
        uint first = history_index + 1u - merchant;
        history[history_index] = actual;
        uint check_offset = merchant_plan_buffer.values[observation + 6u];
        uint check_count = merchant_plan_buffer.values[observation + 7u];
        for (uint check = 0u; check < check_count; ++check) {
            uint remaining = merchant_target_buffer.ids[check_offset++];
            uint requirement_count = merchant_target_buffer.ids[check_offset++];
            uint missing = 0u;
            for (uint requirement = 0u; requirement < requirement_count; ++requirement) {
                uint target = merchant_target_buffer.ids[check_offset++];
                uint required = merchant_target_buffer.ids[check_offset++];
                uint available = 0u;
                for (uint probe = first; probe <= history_index; ++probe)
                    if (history[probe] == target) available++;
                if (required > available) missing += required - available;
                if (missing > remaining) return false;
            }
        }
#endif
#ifndef RT2_S_SINGLE_OBSERVATION_GAP
    }
#endif
    return true;
}
#else
#if RT2_S_EARLY_REJECTION
// Called only after this lane's current observation is complete. Surviving
// roots still execute the original merchant cadence below, including the tail.
bool merchant_observation_matches(uint ordinal, uint lane, uint observed[5], uint slot_count, uint sequence_count) {
    for (uint index = 0u; index < slot_count; ++index) {
        uint base = 7u + index * 3u;
        if (merchant_plan_buffer.values[base] == ordinal && merchant_plan_buffer.values[base + 1u] == lane &&
            observed[ordinal - 1u] != merchant_plan_buffer.values[base + 2u]) return false;
    }
    uint sequence_base = 7u + slot_count * 3u;
    for (uint index = 0u; index < sequence_count; ++index) {
        uint base = sequence_base + index * 5u;
        uint count = merchant_plan_buffer.values[base + 1u];
        if (merchant_plan_buffer.values[base] != lane || ordinal > count) continue;
        uint target_offset = merchant_plan_buffer.values[base + 3u];
        uint target_count = merchant_plan_buffer.values[base + 4u];
        if (merchant_plan_buffer.values[base + 2u] == 0u) {
            uint target = merchant_target_buffer.ids[target_offset + ordinal - 1u];
            if (target != INVALID_ID && observed[ordinal - 1u] != target) return false;
            continue;
        }
        uint required = 0u;
        for (uint probe = 0u; probe < target_count; ++probe)
            if (merchant_target_buffer.ids[target_offset + probe] != INVALID_ID) required++;
        uint remaining = count - ordinal;
        if (remaining >= required) continue;
        uint missing = 0u;
        for (uint target_index = 0u; target_index < target_count; ++target_index) {
            uint target = merchant_target_buffer.ids[target_offset + target_index];
            if (target == INVALID_ID) continue;
            bool repeated = false;
            for (uint probe = 0u; probe < target_index; ++probe)
                repeated = repeated || merchant_target_buffer.ids[target_offset + probe] == target;
            if (repeated) continue;
            uint requested = 0u, actual = 0u;
            for (uint probe = target_index; probe < target_count; ++probe)
                if (merchant_target_buffer.ids[target_offset + probe] == target) requested++;
            for (uint probe = 0u; probe < ordinal; ++probe)
                if (observed[probe] == target) actual++;
            if (requested > actual) missing += requested - actual;
            if (missing > remaining) return false;
        }
    }
    return true;
}
#endif

#ifndef RT2_S_BEFORE_U
#define RT2_S_BEFORE_U 12u
#define RT2_S_BETWEEN 1u
#define RT2_S_AFTER_R 13u
#endif

bool evaluate_merchant_colorless(uint64_t root) {
    uint slot_count = merchant_plan_buffer.values[0u];
    uint sequence_count = merchant_plan_buffer.values[1u];
    if (slot_count == 0u && sequence_count == 0u) return true;
    uint uncommon_pool_count = merchant_plan_buffer.values[2u];
    uint rare_pool_count = merchant_plan_buffer.values[3u];
    uint player_slot = merchant_plan_buffer.values[4u];
    uint64_t shops_hash = make_u64(merchant_plan_buffer.values[5u], merchant_plan_buffer.values[6u]);
    if (uncommon_pool_count == 0u || rare_pool_count == 0u) return true;
    rng_initialize(root + uint64_t(player_slot) + shops_hash);
    uint uncommon[5];
    uint rare[5];
    uint max_ordinal = 0u;
    for (uint index = 0u; index < slot_count; ++index)
        max_ordinal = max(max_ordinal, merchant_plan_buffer.values[7u + index * 3u]);
    uint sequence_base = 7u + slot_count * 3u;
    for (uint index = 0u; index < sequence_count; ++index)
        max_ordinal = max(max_ordinal, merchant_plan_buffer.values[sequence_base + index * 5u + 1u]);
    for (uint ordinal = 1u; ordinal <= max_ordinal; ++ordinal) {
        for (uint call = 0u; call < RT2_S_BEFORE_U; ++call) consume_rng();
        uncommon[ordinal - 1u] = next_int(uncommon_pool_count);
#ifdef RT2_S_CANONICAL_UNCOMMON_OFFSET
        uncommon[ordinal - 1u] = merchant_target_buffer.ids[RT2_S_CANONICAL_UNCOMMON_OFFSET + uncommon[ordinal - 1u]];
#endif
#if RT2_S_EARLY_REJECTION
        if (!merchant_observation_matches(ordinal, 0u, uncommon, slot_count, sequence_count)) return false;
#endif
        for (uint call = 0u; call < RT2_S_BETWEEN; ++call) consume_rng();
        rare[ordinal - 1u] = next_int(rare_pool_count);
#ifdef RT2_S_CANONICAL_RARE_OFFSET
        rare[ordinal - 1u] = merchant_target_buffer.ids[RT2_S_CANONICAL_RARE_OFFSET + rare[ordinal - 1u]];
#endif
#if RT2_S_EARLY_REJECTION
        if (!merchant_observation_matches(ordinal, 1u, rare, slot_count, sequence_count)) return false;
#endif
        for (uint call = 0u; call < RT2_S_AFTER_R; ++call) consume_rng();
#if !RT2_S_EARLY_REJECTION
        for (uint index = 0u; index < slot_count; ++index) {
            uint base = 7u + index * 3u;
            if (merchant_plan_buffer.values[base] != ordinal) continue;
            uint actual = merchant_plan_buffer.values[base + 1u] == 0u ? uncommon[ordinal - 1u] : rare[ordinal - 1u];
            if (actual != merchant_plan_buffer.values[base + 2u]) return false;
        }
        for (uint index = 0u; index < sequence_count; ++index) {
            uint base = sequence_base + index * 5u;
            uint count = merchant_plan_buffer.values[base + 1u];
            if (count != ordinal) continue;
            uint target_offset = merchant_plan_buffer.values[base + 3u];
            uint target_count = merchant_plan_buffer.values[base + 4u];
            bool ordered = merchant_plan_buffer.values[base + 2u] == 0u;
            if (ordered) {
                for (uint target_index = 0u; target_index < target_count; ++target_index) {
                    uint target = merchant_target_buffer.ids[target_offset + target_index];
                    if (target == INVALID_ID) continue;
                    if (target_index >= count) return false;
                    uint actual = merchant_plan_buffer.values[base] == 0u ? uncommon[target_index] : rare[target_index];
                    if (actual != target) return false;
                }
            } else {
                for (uint target_index = 0u; target_index < target_count; ++target_index) {
                    uint target = merchant_target_buffer.ids[target_offset + target_index];
                    if (target == INVALID_ID) continue;
                    uint requested = 0u;
                    uint actual = 0u;
                    for (uint probe = 0u; probe < target_count; ++probe)
                        if (merchant_target_buffer.ids[target_offset + probe] == target) requested++;
                    for (uint probe = 0u; probe < count; ++probe)
                        if ((merchant_plan_buffer.values[base] == 0u ? uncommon[probe] : rare[probe]) == target) actual++;
                    if (actual < requested) return false;
                }
            }
        }
#endif
    }
    return true;
}
#endif

void append_output(uint64_t logical_ordinal) {
    uint slot = atomicAdd(output_header.values[2u], 1u);
    if (slot >= batch_meta.values[5u]) {
        atomicExchange(output_header.values[3u], 1u);
        return;
    }
    compact_output.values[slot * 2u] = uint(logical_ordinal);
    compact_output.values[slot * 2u + 1u] = uint(logical_ordinal >> 32u);
}

void process_candidate(uint input_index) {
    uint input_count = batch_meta.values[3u];
    if (input_index >= input_count) return;

    uint64_t logical_ordinal = uint64_t(input_index);
    if (batch_meta.values[4u] != 0u) {
        logical_ordinal = make_u64(compact_input.values[input_index * 2u], compact_input.values[input_index * 2u + 1u]);
    }
    if (logical_ordinal >= uint64_t(batch_meta.values[2u])) return;
    uint64_t global_ordinal = make_u64(batch_meta.values[0u], batch_meta.values[1u]) + logical_ordinal;
    if (evaluate_merchant_colorless(root_hash_for_ordinal(global_ordinal))) append_output(logical_ordinal);
}

void record_processed_workgroup() {
    if (gl_LocalInvocationIndex != 0u) return;
    uint first_input = gl_WorkGroupID.x * CANDIDATES_PER_WORKGROUP;
    uint input_count = batch_meta.values[3u];
    if (first_input >= input_count) return;
    uint admitted = min(CANDIDATES_PER_WORKGROUP, input_count - first_input);
    atomicAdd(output_header.values[4u], admitted);
}

void main() {
    record_processed_workgroup();
    uint first_input = gl_GlobalInvocationID.x * SEEDS_PER_INVOCATION;
#ifdef RT2_S_STABLE_ORDERED_COMPACTION
    uint keep_mask = 0u;
    if (first_input < batch_meta.values[3u] && batch_meta.values[4u] == 0u) {
        uint64_t global_ordinal = make_u64(batch_meta.values[0u], batch_meta.values[1u]) + uint64_t(first_input);
        uint64_t seed_first8;
        uint seed_tail4;
        encode_seed12_packed(global_ordinal, seed_first8, seed_tail4);
        for (uint offset = 0u; offset < SEEDS_PER_INVOCATION; ++offset) {
            uint input_index = first_input + offset;
            if (input_index >= batch_meta.values[3u] || uint64_t(input_index) >= uint64_t(batch_meta.values[2u])) break;
            if (evaluate_merchant_colorless(root_hash_for_seed12_packed(seed_first8, seed_tail4)))
                keep_mask |= 1u << offset;
            if (offset + 1u < SEEDS_PER_INVOCATION) advance_seed12_packed(seed_first8, seed_tail4);
        }
    }

    keep_masks.values[gl_GlobalInvocationID.x] = keep_mask;
    stable_invocation_counts[gl_LocalInvocationIndex] = uint(bitCount(keep_mask));
    barrier();
    if (gl_LocalInvocationIndex == 0u) {
        uint block_count = 0u;
        for (uint invocation = 0u; invocation < 64u; ++invocation)
            block_count += stable_invocation_counts[invocation];
        block_counts.values[gl_WorkGroupID.x] = block_count;
        atomicAdd(output_header.values[2u], block_count);
    }
    return;
#endif
    if (first_input >= batch_meta.values[3u]) return;
    if (batch_meta.values[4u] == 0u) {
        uint64_t global_ordinal = make_u64(batch_meta.values[0u], batch_meta.values[1u]) + uint64_t(first_input);
        uint64_t seed_first8;
        uint seed_tail4;
        encode_seed12_packed(global_ordinal, seed_first8, seed_tail4);
        for (uint offset = 0u; offset < SEEDS_PER_INVOCATION; ++offset) {
            uint input_index = first_input + offset;
            if (input_index >= batch_meta.values[3u] || uint64_t(input_index) >= uint64_t(batch_meta.values[2u])) break;
            if (evaluate_merchant_colorless(root_hash_for_seed12_packed(seed_first8, seed_tail4)))
                append_output(uint64_t(input_index));
            if (offset + 1u < SEEDS_PER_INVOCATION) advance_seed12_packed(seed_first8, seed_tail4);
        }
        return;
    }
    for (uint offset = 0u; offset < SEEDS_PER_INVOCATION; ++offset) {
        uint input_index = first_input + offset;
        if (input_index >= batch_meta.values[3u]) break;
        process_candidate(input_index);
    }
}
