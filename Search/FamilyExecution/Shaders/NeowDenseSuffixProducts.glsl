// The low and high two-character words use the same immutable xxHash products.
// Multiplication modulo 2^64 distributes over low16 + (high16 << 16).
uint64_t suffix_product(uint pair) {
    uint at = __RT2_SUFFIX_TABLE_OFFSET__u + 2u * pair;
    return make_u64(prefix_hash_cache_value(at), prefix_hash_cache_value(at + 1u));
}

void main() {
    uint invocation = gl_GlobalInvocationID.x;
    uint first = (invocation / 64u) * 512u + invocation % 64u;
    uint count = batch.values[3u];
    if (first >= count) return;
    if (first == 0u) header.values[4u] = count;
    uint position = prefix_hash_cache_value(0u) + first;
    uint row = position / PREFIX_HASH_BLOCK_SIZE;
    uint suffix = position - row * PREFIX_HASH_BLOCK_SIZE;
    uint highPair = suffix / 1156u;
    uint lowPair = suffix - highPair * 1156u;
    if (row >= prefix_hash_cache_value(1u)) { atomicExchange(header.values[3u], 1u); return; }
    uint64_t prefix = prefix_hash_cache_load(row);
    uint64_t upperProduct = suffix_product(highPair);
    for (uint lane = 0u; lane < 8u; lane++) {
        uint ordinal = first + lane * 64u;
        uint64_t root = prefix ^ (upperProduct + (suffix_product(lowPair) << 16u));
        root = rotl64(root, 23u) * prime2() + prime3();
        root ^= root >> 33u;
        root *= prime2();
        root ^= root >> 29u;
        root *= prime3();
        root ^= root >> 32u;
        RngState event_rng; uint curse_ordinal, curse;
#if N_LEAFY_PRE_GATE || N_TRANSFORM_META_OFFSET >= 0 || N_MODERN_TRANSFORM_GATE
        if (leafy_pre_gate(root) && draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u) {
#else
        if (draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u) {
#endif
            uint slot = atomicAdd(header.values[6u], 1u);
            if (slot < batch.values[6u]) {
                uint dst = slot * 3u;
                curse_survivors.values[dst] = ordinal;
                curse_survivors.values[dst+1u] = uint(root);
                curse_survivors.values[dst+2u] = uint(root >> 32u);
            } else atomicExchange(header.values[3u], 1u);
        }
        if (lane == 7u || ordinal + 64u >= count) break;
        lowPair += 64u;
        if (lowPair >= 1156u) {
            lowPair -= 1156u;
            if (++highPair == 1156u) {
                highPair = 0u;
                if (++row >= prefix_hash_cache_value(1u)) { atomicExchange(header.values[3u], 1u); return; }
                prefix = prefix_hash_cache_load(row);
            }
            upperProduct = suffix_product(highPair);
        }
    }
}
