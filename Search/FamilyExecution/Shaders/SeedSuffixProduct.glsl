uint64_t suffix_product(uint rank) {
    uint at = /*__TABLE_OFFSET__*/u + rank * 2u;
    return make_u64(prefix_hash_cache_value(at), prefix_hash_cache_value(at + 1u));
}
