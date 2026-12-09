// Called only for a checked batch-local ordinal. Prefix rows cover the original
// batch, even when the private input is unordered or a dispatch starts mid-list.
layout(set=0,binding=11,std430) readonly restrict buffer CPrefix { uint v[]; } prefix;
uint64_t cr_pair_product(uint rank) {
    uint index = /*__TABLE_OFFSET__*/u + 2u * rank;
    return cr_make_u64(prefix.v[index], prefix.v[index + 1u]);
}
uint64_t cr_compact_root(uint ordinal) {
    if (batch_meta.values[4] != 2u)
        return cr_hash_seed12(cr_make_u64(batch_meta.values[0],batch_meta.values[1]) + uint64_t(ordinal));
    uint position = prefix.v[0] + ordinal;
    uint row = position / 1336336u, suffix = position % 1336336u;
    uint index = 4u + row * 4u;
    uint64_t hash = cr_make_u64(prefix.v[index], prefix.v[index + 1u]);
    hash ^= cr_pair_product(suffix / 1156u) + (cr_pair_product(suffix % 1156u) << 16u);
    hash = cr_rotl64(hash,23u) * cr_prime2() + cr_prime3();
    hash ^= hash >> 33u; hash *= cr_prime2(); hash ^= hash >> 29u; hash *= cr_prime3();
    return hash ^ (hash >> 32u);
}
