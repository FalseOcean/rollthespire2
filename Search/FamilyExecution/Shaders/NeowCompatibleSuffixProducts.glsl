// The table contains rotl23(tail4 * prime1). Rotate the prefix separately before XOR.
uint64_t suffix_product(uint pair) {
    uint at = __RT2_SUFFIX_TABLE_OFFSET__u + 2u * pair;
    return make_u64(prefix_hash_cache_value(at), prefix_hash_cache_value(at + 1u));
}

uint64_t rotated_prefix(uint row) {
    uint64_t v = prefix_hash_cache_load(row);
    uint lo = uint(v), hi = uint(v >> 32u);
    return make_u64((lo << 23u) | (hi >> 9u), (hi << 23u) | (lo >> 9u));
}

void main() {
    uint invocation = gl_GlobalInvocationID.x;
    uint first = (invocation / 64u) * 512u + invocation % 64u;
    uint count = batch.values[3u];
    if (first >= count) return;
    if (first == 0u) header.values[4u] = count;
#ifndef RT2_MAPPED_SOURCE
    uint position = prefix_hash_cache_value(0u) + first;
    uint row = position / PREFIX_HASH_BLOCK_SIZE;
    uint suffix = position - row * PREFIX_HASH_BLOCK_SIZE;
    if (row >= prefix_hash_cache_value(1u)) { atomicExchange(header.values[3u], 1u); return; }
    uint64_t prefix = rotated_prefix(row);
#endif
    for (uint lane = 0u; lane < 8u; lane++) {
        uint ordinal = first + lane * 64u;
__RT2_SUFFIX_CANDIDATE__
        if (lane == 7u || ordinal + 64u >= count) break;
#ifndef RT2_MAPPED_SOURCE
        suffix += 64u;
        if (suffix >= PREFIX_HASH_BLOCK_SIZE) {
            suffix -= PREFIX_HASH_BLOCK_SIZE;
            if (++row >= prefix_hash_cache_value(1u)) { atomicExchange(header.values[3u], 1u); return; }
            prefix = rotated_prefix(row);
        }
#endif
    }
}
