// Each group shares the upper two characters of a four-character suffix.
// The prefix table is for the whole logical batch, including dispatch offsets.
uint64_t suffix_product(uint rank) {
    uint at = /*__TABLE_OFFSET__*/u + rank * 2u;
    return make_u64(prefix_hash_cache_value(at), prefix_hash_cache_value(at + 1u));
}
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
    uint64_t upperProduct = suffix_product(upper % tile);
    for (uint low = begin + gl_LocalInvocationIndex; low < end; low += 64u) {
        uint ordinal = start + base + low - firstLow;
        uint64_t hash = prefix ^ (upperProduct + (suffix_product(low) << 16u));
        hash = rotl64(hash, 23u) * prime2() + prime3();
        hash ^= hash >> 33u; hash *= prime2(); hash ^= hash >> 29u; hash *= prime3();
        uint64_t root = hash ^ (hash >> 32u);
        if (may_supply_prefix(root) && matches(root)) {
            uint slot = atomicAdd(header.v[2], 1u);
            if (slot >= batch.v[5]) { atomicOr(header.v[3], 2u); return; }
            output_ids.v[slot] = ordinal;
        }
    }
}
