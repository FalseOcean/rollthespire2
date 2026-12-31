layout(set = 0, binding = 6, std430) readonly restrict buffer PrefixHashBuffer { uint words[]; } prefix_buffer;
uint prefix_hash_cache_value(uint index) { return prefix_buffer.words[index]; }
/*__RT2_SEED_PREFIX_TABLE__*/

bool load_compact_root(uint logical_ordinal, out uint64_t root) {
#ifdef RT2_MAPPED_SOURCE
    root = rt2_root(make_u64(batch_meta.values[0],batch_meta.values[1]) + uint64_t(logical_ordinal));
    return true;
#endif
    uint row, suffix, tail4;
    uint64_t prefix;
    if (!prefix_hash_cache_initialize(logical_ordinal, row, suffix, tail4, prefix)) {
        atomicOr(output_header.values[3u], 4u);
        return false;
    }
    root = prefix ^ (uint64_t(tail4) * prime1());
    root = rotl64(root, 23u) * prime2() + prime3();
    root ^= root >> 33u;
    root *= prime2();
    root ^= root >> 29u;
    root *= prime3();
    root ^= root >> 32u;
    return true;
}
