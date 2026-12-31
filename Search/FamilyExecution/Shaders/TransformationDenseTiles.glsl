// Rotate the two words explicitly, including the unpaired edge.
uint64_t rotate_tile_23(uint64_t value) {
    uint lower = uint(value), upper = uint(value >> 32u);
    return make_u64((lower << 23u) | (upper >> 9u), (upper << 23u) | (lower >> 9u));
}

void evaluate_tile_root(uint ordinal, uint64_t root) {
#ifdef RT2_MATCH_ORDINAL
    bool matched = rt2_match_ordinal(make_u64(batch.v[0], batch.v[1]) + uint64_t(ordinal));
#else
#ifdef RT2_MAPPED_SOURCE
    root = rt2_root(make_u64(batch.v[0], batch.v[1]) + uint64_t(ordinal));
#endif
    bool matched = /*__MATCH_ROOT__*/;
#endif
    if (matched) {
        uint slot = atomicAdd(header.v[2], 1u);
        if (slot >= batch.v[5]) { atomicOr(header.v[3], 2u); return; }
        output_ids.v[slot] = ordinal;
    }
}

// A tile has a common upper pair of characters in a four-character suffix.
// The prefix table is for the whole logical batch, including dispatch offsets.
void evaluate_tiles() {
    const uint tile = 1156u;
    uint start = batch.v[6], size = batch.v[3];
    if (start > batch.v[2] || size > batch.v[2] - start) { atomicOr(header.v[3], 1u); return; }
    uint offset = prefix_hash_cache_value(0u) + start;
    uint group = gl_WorkGroupID.x, base = group * tile, firstLow = offset % tile;
    if (base >= size + firstLow) return;
    uint upper = offset / tile + group, row = upper / tile;
    if (row >= prefix_hash_cache_value(1u)) { atomicOr(header.v[3], 4u); return; }
    uint begin = group == 0u ? firstLow : 0u;
    uint end = min(tile, size + firstLow - base);
    if (gl_LocalInvocationIndex == 0u) atomicAdd(header.v[4], end - begin);
    uint64_t prefix = prefix_hash_cache_load(row);
    // Pair adjacent complete tiles in the same prefix row. Each group
    // accounts for one full tile above. Together they own every column
    // exactly once and reuse its low product for both roots.
    uint first = group & ~1u;
    uint pairBase = first * tile;
    uint high = (offset / tile + first) % tile;
    if ((first != 0u || firstLow == 0u) && pairBase + 2u * tile <= size + firstLow && high < tile - 1u) {
        u64vec2 products = u64vec2(suffix_product(high), suffix_product(high + 1u));
        uint lane = (group & 1u) * 64u + gl_LocalInvocationIndex;
        for (uint low = lane; low < tile; low += 128u) {
            uint ordinal = start + pairBase + low - firstLow;
            u64vec2 h = u64vec2(prefix) ^ (products + (suffix_product(low) << 16u));
            h = u64vec2(rotate_tile_23(h.x), rotate_tile_23(h.y)) * prime2() + prime3();
            h ^= h >> 33u; h *= prime2(); h ^= h >> 29u; h *= prime3();
            h ^= h >> 32u;
            evaluate_tile_root(ordinal, h.x);
            evaluate_tile_root(ordinal + tile, h.y);
        }
        return;
    }
    uint64_t upperProduct = suffix_product(upper % tile);
    for (uint low = begin + gl_LocalInvocationIndex; low < end; low += 64u) {
        uint ordinal = start + base + low - firstLow;
        uint64_t hash = prefix ^ (upperProduct + (suffix_product(low) << 16u));
        hash = rotate_tile_23(hash) * prime2() + prime3();
        hash ^= hash >> 33u; hash *= prime2(); hash ^= hash >> 29u; hash *= prime3();
        uint64_t root = hash ^ (hash >> 32u);
        evaluate_tile_root(ordinal, root);
    }
}
