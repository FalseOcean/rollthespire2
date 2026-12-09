// The low and high two-character words use the same immutable xxHash products.
// Multiplication modulo 2^64 distributes over low16 + (high16 << 16).
uint64_t suffix_product(uint pair) {
    uint at = __RT2_SUFFIX_TABLE_OFFSET__u + 2u * pair;
    return make_u64(prefix_hash_cache_value(at), prefix_hash_cache_value(at + 1u));
}

__RT2_SUFFIX_TILE_HELPERS__void main() {
__RT2_SUFFIX_ENUMERATION__
    }
}
