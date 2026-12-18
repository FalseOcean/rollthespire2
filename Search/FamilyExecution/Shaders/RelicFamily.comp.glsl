#version 450
#extension GL_EXT_shader_explicit_arithmetic_types_int64 : require

layout(local_size_x = 64, local_size_y = 1, local_size_z = 1) in;

const uint LANE_COUNT = 4u;
const uint PREDICATE_STRIDE = 9u;
const uint SHOP_PREDICATE_STRIDE = 4u;
const uint INVALID_ID = 65535u;
const uint SEEDS_PER_INVOCATION = 8u;
const uint CANDIDATES_PER_WORKGROUP = 64u * SEEDS_PER_INVOCATION;
const int MAX_LOCAL_STATE = 64;

// batch: base low/high, batch count, physical input count, dense/compact mode, output capacity
layout(set = 0, binding = 0, std430) readonly restrict buffer BatchMeta { uint values[]; } batch_meta;
layout(set = 0, binding = 1, std430) readonly restrict buffer InputOrdinals { uint values[]; } input_ordinals;
layout(set = 0, binding = 2, std430) readonly restrict buffer PoolIds { uint values[]; } pool_ids;
layout(set = 0, binding = 3, std430) readonly restrict buffer EntryFlags { uint values[]; } entry_flags;
layout(set = 0, binding = 4, std430) readonly restrict buffer BucketMeta { uvec4 values[]; } bucket_meta;
// bucket count, last required bucket, always reject, predicate count, shop predicate count,
// output capacity, local-state capacity, seeds/invocation, positive depths[4], exclusion depths[4],
// tracked-position offsets[4], tracked-position counts[4]
layout(set = 0, binding = 5, std430) readonly restrict buffer PlanMeta { uint values[]; } plan_meta;
layout(set = 0, binding = 6, std430) readonly restrict buffer Predicates { uint values[]; } predicates;
layout(set = 0, binding = 7, std430) readonly restrict buffer PredicateTargetIndexes { uint values[]; } predicate_targets;
layout(set = 0, binding = 8, std430) readonly restrict buffer TrackedInitialPositions { uint values[]; } tracked_initial_positions;
// magic, ABI, survivors, overflow, processed, plan tag, reserved, reserved
layout(set = 0, binding = 9, std430) restrict buffer OutputHeader { uint values[]; } output_header;
layout(set = 0, binding = 10, std430) restrict buffer OutputOrdinals { uint values[]; } output_ordinals;
layout(set = 0, binding = 11, std430) readonly restrict buffer ShopPredicates { uint values[]; } shop_predicates;
layout(set = 0, binding = 12, std430) readonly restrict buffer ShopTargets { uint values[]; } shop_targets;
/*__RT2_RFULL_BINDING__*/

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
void consume_shuffle(uint length) {
#ifdef RT2_R_CHILD_SHUFFLE
    next_u64();
#else
    for (uint count = length; count > 1u; --count) next_int(count);
#endif
}

/*__RT2_RFULL_FUNCTIONS__*/

/*__RT2_VISIBLE_SEED_ROOT_HASH__*/

uint lane_from_kind(uint kind) { return kind >= 1u && kind <= 4u ? kind - 1u : 0xffffffffu; }
bool position_matches(uint position, uint range_mode, uint range_value) {
    return range_mode == 0u ? position < range_value : position + 1u == range_value;
}
bool evaluate_tracked_lane(uint lane, uint state[MAX_LOCAL_STATE]) {
    for (uint predicate_index = 0u; predicate_index < plan_meta.values[3u]; ++predicate_index) {
        uint b = predicate_index * PREDICATE_STRIDE;
        if (predicates.values[b] != lane) continue;
        uint range_mode = predicates.values[b + 1u];
        uint range_value = predicates.values[b + 2u];
        uint any_offset = predicates.values[b + 3u]; uint any_count = predicates.values[b + 4u];
        uint all_offset = predicates.values[b + 5u]; uint all_count = predicates.values[b + 6u];
        uint ban_offset = predicates.values[b + 7u]; uint ban_count = predicates.values[b + 8u];
        bool found_any = any_count == 0u;
        for (uint index = 0u; index < any_count; ++index)
            if (position_matches(state[predicate_targets.values[any_offset + index]], range_mode, range_value))
                found_any = true;
        if (!found_any) return false;
        for (uint index = 0u; index < all_count; ++index)
            if (!position_matches(state[predicate_targets.values[all_offset + index]], range_mode, range_value))
                return false;
        for (uint index = 0u; index < ban_count; ++index)
            if (position_matches(state[predicate_targets.values[ban_offset + index]], range_mode, range_value))
                return false;
    }
    return true;
}
uint shop_draw_id(uint state[MAX_LOCAL_STATE], uint remaining, uint length, uint draw_index) {
    uint observed = 0u;
    for (uint cursor = length; cursor > remaining; --cursor) {
        uint entry_index = state[cursor - 1u];
        if ((entry_flags.values[entry_index] & 1u) == 0u) continue;
        if (observed == draw_index) return pool_ids.values[entry_index];
        observed++;
    }
    return INVALID_ID;
}
bool shop_contains(uint state[MAX_LOCAL_STATE], uint remaining, uint length, uint range_mode, uint range_value, uint target) {
    if (range_mode == 1u) return shop_draw_id(state, remaining, length, range_value - 1u) == target;
    for (uint index = 0u; index < range_value; ++index)
        if (shop_draw_id(state, remaining, length, index) == target) return true;
    return false;
}
bool evaluate_shop_lane(uint state[MAX_LOCAL_STATE], uint remaining, uint length) {
    for (uint predicate_index = 0u; predicate_index < plan_meta.values[3u]; ++predicate_index) {
        uint b = predicate_index * PREDICATE_STRIDE;
        if (predicates.values[b] != 3u) continue;
        uint range_mode = predicates.values[b + 1u];
        uint range_value = predicates.values[b + 2u];
        uint any_offset = predicates.values[b + 3u]; uint any_count = predicates.values[b + 4u];
        uint all_offset = predicates.values[b + 5u]; uint all_count = predicates.values[b + 6u];
        uint ban_offset = predicates.values[b + 7u]; uint ban_count = predicates.values[b + 8u];
        bool found_any = any_count == 0u;
        for (uint index = 0u; index < any_count; ++index)
            if (shop_contains(state, remaining, length, range_mode, range_value, predicate_targets.values[any_offset + index]))
                found_any = true;
        if (!found_any) return false;
        for (uint index = 0u; index < all_count; ++index)
            if (!shop_contains(state, remaining, length, range_mode, range_value, predicate_targets.values[all_offset + index]))
                return false;
        for (uint index = 0u; index < ban_count; ++index)
            if (shop_contains(state, remaining, length, range_mode, range_value, predicate_targets.values[ban_offset + index]))
                return false;
    }
    return true;
}
bool evaluate_shop_sequences(uint state[MAX_LOCAL_STATE], uint remaining, uint length) {
    for (uint predicate_index = 0u; predicate_index < plan_meta.values[4u]; ++predicate_index) {
        uint b = predicate_index * SHOP_PREDICATE_STRIDE;
        uint count = shop_predicates.values[b];
        uint mode = shop_predicates.values[b + 1u];
        uint target_offset = shop_predicates.values[b + 2u];
        uint target_count = shop_predicates.values[b + 3u];
        if (mode == 0u) {
            for (uint index = 0u; index < target_count; ++index) {
                uint target = shop_targets.values[target_offset + index];
                if (target == INVALID_ID) continue;
                if (shop_draw_id(state, remaining, length, index) != target) return false;
            }
        } else {
            for (uint index = 0u; index < target_count; ++index) {
                uint target = shop_targets.values[target_offset + index];
                if (target == INVALID_ID) continue;
                uint requested = 0u;
                uint actual = 0u;
                for (uint probe = 0u; probe < target_count; ++probe)
                    if (shop_targets.values[target_offset + probe] == target) requested++;
                for (uint probe = 0u; probe < count; ++probe)
                    if (shop_draw_id(state, remaining, length, probe) == target) actual++;
                if (actual < requested) return false;
            }
        }
    }
    return true;
}
void append_output(uint logical_ordinal) {
    uint slot = atomicAdd(output_header.values[2u], 1u);
    if (slot >= plan_meta.values[5u]) {
        atomicExchange(output_header.values[3u], 1u);
        atomicAdd(output_header.values[6u], 1u);
        return;
    }
    output_ordinals.values[slot] = logical_ordinal;
#ifdef RT2_R_SMALL_HEADER_CAPACITY
    if (slot < RT2_R_SMALL_HEADER_CAPACITY)
        output_header.values[RT2_R_SMALL_HEADER_OFFSET + slot] = logical_ordinal;
#endif
}

#if defined(RT2_R_REQUIRED_PREFIX) || defined(RT2_R_SHOP_AND_PREFIX)
bool keeps_required_prefix(uint bucket, uint mask) {
    uint depth = predicates.values[2u];
    for (uint length = bucket_meta.values[bucket].y; length > depth; length--) {
        uint selected = next_int(length);
        if (((mask >> selected) & 1u) != 0u) return false;
        mask |= ((mask >> (length - 1u)) & 1u) << selected;
    }
    return true;
}
#endif

void process_candidate_with_root(uint logical, uint64_t root) {
    /*__RT2_RFULL_SEQUENCE_BEGIN__*/
    rng_initialize(root + make_u64(0xda243e80u, 0x1a8a7b60u));

#ifdef RT2_R_SHOP_POSITION
    uint shop_bucket = plan_meta.values[28u];
#ifdef RT2_R_SHOP_AND_PREFIX
    // Both observations fork once in the original parent bucket order.
    uint ordinary_bucket = plan_meta.values[32u];
    uint first = min(shop_bucket, ordinary_bucket), last = max(shop_bucket, ordinary_bucket);
    for (uint i = 0u; i < first; i++) next_u64();
    uint64_t first_child = next_u64();
    for (uint i = first + 1u; i < last; i++) next_u64();
    uint64_t last_child = next_u64();
    uint64_t shop_child = first == shop_bucket ? first_child : last_child;
    uint64_t ordinary_child = first == shop_bucket ? last_child : first_child;
#else
    for (uint i = 0u; i < shop_bucket; i++) next_u64();
    uint64_t shop_child = next_u64();
#endif
    rng_initialize(shop_child);
    uint length = plan_meta.values[29u], position = plan_meta.values[30u], slots = plan_meta.values[31u];
    for (;;) {
        uint selected = length > 1u ? next_int(length) : 0u;
        if (selected == position) {
            if ((slots & 1u) == 0u) return;
            break;
        }
        slots >>= 1u;
        if (slots == 0u) return;
        if (--length == position) position = selected;
    }
#ifdef RT2_R_SHOP_AND_PREFIX
    rng_initialize(ordinary_child);
    if (!keeps_required_prefix(ordinary_bucket, plan_meta.values[33u])) return;
#elif !defined(RT2_R_ONLY_SHOP)
    rng_initialize(root + make_u64(0xda243e80u, 0x1a8a7b60u));
#endif
#endif
#if defined(RT2_R_SHOP_AND_PREFIX) || (defined(RT2_R_SHOP_POSITION) && defined(RT2_R_ONLY_SHOP))
    // Both prepared rank checks, or the sole shop check, are complete.
#elif defined(RT2_R_REQUIRED_PREFIX) || defined(RT2_R_ORDERED_SHOP_DRAWS)
    uint bucket = plan_meta.values[1u];
    for (uint i = 0u; i < bucket; i++) next_u64();
    uint64_t child = next_u64();
    rng_initialize(child);
#ifdef RT2_R_ORDERED_SHOP_DRAWS
    uint length = bucket_meta.values[bucket].y;
    for (uint draw = 0u; draw < plan_meta.values[28u]; draw++, length--) {
        uint selected = length > 1u ? next_int(length) : 0u;
        if (selected != plan_meta.values[29u + draw]) return;
    }
#else
    if (!keeps_required_prefix(bucket, plan_meta.values[28u])) return;
#endif
#elif defined(RT2_R_CAPSULE_SHOP_FIRST)
    // Earlier raw buckets each fork one child. Every entry in this Shop bucket
    // can be sold, so the very first frozen tail is the requested shop draw.
    uint shop_bucket = plan_meta.values[1u];
    for (uint b = 0u; b < shop_bucket; ++b) next_u64();
    uint64_t shop_seed = next_u64();
    rng_initialize(shop_seed);
    uvec4 shop = bucket_meta.values[shop_bucket];
    uint picked = shop.y > 1u ? mc_next_int(shop.y) : 0u;
    if (pool_ids.values[shop.x + picked] != shop_targets.values[0u]) return;
    // No ordinary observations follow. Capsule evaluation starts from root.
#else
    uint state[MAX_LOCAL_STATE];
    for (uint bucket_index = 0u; bucket_index < plan_meta.values[0u]; ++bucket_index) {
        uvec4 meta = bucket_meta.values[bucket_index];
        uint offset = meta.x;
        uint length = meta.y;
        uint packed = meta.z;
        uint scope = packed & 0xffu;
        uint kind = (packed >> 8u) & 0xffu;
        if (scope == 0u) { consume_shuffle(length); continue; }
        if (bucket_index > plan_meta.values[1u]) break;
        uint lane = lane_from_kind(kind);
#ifdef RT2_R_SHOP_POSITION
        if (lane == 3u) { consume_shuffle(length); continue; }
#endif
        uint positive_depth = lane == 0xffffffffu ? 0u : plan_meta.values[8u + lane];
        uint exclusion_depth = lane == 0xffffffffu ? 0u : plan_meta.values[12u + lane];
        uint target_depth = max(positive_depth, exclusion_depth);
        if (lane == 0xffffffffu || target_depth == 0u) { consume_shuffle(length); continue; }

#ifdef RT2_R_CHILD_SHUFFLE
        uint64_t seed = next_u64();
        u64vec4 parent = u64vec4(s0, s1, s2, s3);
        rng_initialize(seed);
#endif

        if (lane == 3u) {
#if !defined(RT2_R_ONLY_RANKS) && !defined(RT2_R_SHOP_POSITION)
#ifdef RT2_R_SHOP_FIRST_TAIL
            // A single ordered Shop row has a fixed first target. Its first
            // shuffled tail still points directly into the captured raw pool.
            uint first_selected = length > 1u ? next_int(length) : 0u;
            uint first_entry = offset + first_selected;
            bool first_eligible = (entry_flags.values[first_entry] & 1u) != 0u;
            if (first_eligible) {
                if (pool_ids.values[first_entry] != shop_targets.values[0u]) return;
                if (target_depth == 1u) {
                    s0=parent.x; s1=parent.y; s2=parent.z; s3=parent.w;
                    continue;
                }
            }
#endif
            for (uint index = 0u; index < length; ++index) state[index] = offset + index;
            uint remaining = length;
            uint observed = 0u;
#ifdef RT2_R_SHOP_FIRST_TAIL
            // Resume from the same first swap even when the raw tail is ineligible.
            state[first_selected] = offset + length - 1u;
            state[length - 1u] = first_entry;
            remaining--;
            observed = uint(first_eligible);
#endif
            while (remaining > 1u && observed < target_depth) {
                uint selected = next_int(remaining);
                uint tail = remaining - 1u;
                uint temporary = state[selected];
                state[selected] = state[tail];
                state[tail] = temporary;
                remaining--;
                uint entry_index = state[tail];
                if ((entry_flags.values[entry_index] & 1u) == 0u) continue;
                observed++;
            }
            if (remaining == 1u && observed < target_depth) {
                uint entry_index = state[0];
                if ((entry_flags.values[entry_index] & 1u) != 0u) {
                    observed++;
                    remaining = 0u;
                }
            }
            if (observed < target_depth) return;
            if (!evaluate_shop_lane(state, remaining, length)) return;
            if (!evaluate_shop_sequences(state, remaining, length)) return;
#ifndef RT2_R_CHILD_SHUFFLE
            if (bucket_index < plan_meta.values[1u]) consume_shuffle(remaining);
#endif
#endif
        } else {
#ifndef RT2_R_ONLY_SHOP
            uint tracked_offset = plan_meta.values[16u + lane];
            uint tracked_count = plan_meta.values[20u + lane];
            for (uint index = 0u; index < tracked_count; ++index)
                state[index] = tracked_initial_positions.values[tracked_offset + index];
            for (uint count = length; count > 1u; --count) {
                uint selected = next_int(count);
                uint tail = count - 1u;
                for (uint index = 0u; index < tracked_count; ++index) {
                    uint position = state[index];
                    if (position == selected) state[index] = tail;
                    else if (position == tail) state[index] = selected;
                }
            }
            uint removed_count = plan_meta.values[24u + lane];
            if (removed_count != 0u) {
                uint first_removed = tracked_count - removed_count;
                for (uint i = 0u; i < first_removed; ++i) {
                    uint raw = state[i];
                    for (uint j = first_removed; j < tracked_count; ++j) {
                        if (state[j] == raw) { state[i] = 0x7fffffffu; break; }
                        if (state[j] < raw) state[i]--;
                    }
                }
            }
            if (!evaluate_tracked_lane(lane, state)) return;
#endif
        }
#ifdef RT2_R_CHILD_SHUFFLE
        s0=parent.x; s1=parent.y; s2=parent.z; s3=parent.w;
#endif
    }
#endif
    /*__RT2_RFULL_SEQUENCE_END__*/
    /*__RT2_RFULL_FILTER__*/
    append_output(logical);
}

void read_compact_ordinal(uint invocation, out uint admitted) {
    // Out-of-range sentinel also covers a proven-impossible plan.
    admitted = batch_meta.values[2u];
    if (plan_meta.values[2u] != 0u) return;

    uint logical = batch_meta.values[4u] == 0u ? invocation : input_ordinals.values[invocation];
    if (logical >= batch_meta.values[2u]) return;
    admitted = logical;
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
    if (first_input >= batch_meta.values[3u]) return;
    bool dense = batch_meta.values[4u] == 0u;
    uint64_t start = make_u64(batch_meta.values[0u], batch_meta.values[1u]);
    uint64_t seed_first8;
    uint seed_tail4;
    if (dense) {
        if (plan_meta.values[2u] != 0u) return;
        encode_seed12_packed(start + uint64_t(first_input), seed_first8, seed_tail4);
    }
    for (uint offset = 0u; offset < SEEDS_PER_INVOCATION; ++offset) {
        uint input_index = first_input + offset;
        if (input_index >= batch_meta.values[3u]) break;
        uint logical = input_index;
        if (dense) {
            if (logical >= batch_meta.values[2u]) break;
        } else {
            read_compact_ordinal(input_index, logical);
            if (logical == batch_meta.values[2u]) continue;
            encode_seed12_packed(start + uint64_t(logical), seed_first8, seed_tail4);
        }
        process_candidate_with_root(logical, root_hash_for_seed12_packed(seed_first8, seed_tail4));
        if (dense && offset + 1u < SEEDS_PER_INVOCATION) advance_seed12_packed(seed_first8, seed_tail4);
    }
}
