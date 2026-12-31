#ifdef N_DENSE_FOLLOW_UP
// Compact the four tiles' sparse successes within the group before starting
// the next check. Excess successes and partial tiles take the scalar test.
shared uint64_t follow_roots[256];
shared uint follow_ordinals[256];
shared uint follow_size;
#endif

void record_suffix_candidate(uint ordinal, uint64_t root) {
#ifdef N_DENSE_FOLLOW_UP
    if (batch.values[4u] != 2u) {
        uint pos = atomicAdd(follow_size, 1u);
        if (pos < 256u) {
            follow_roots[pos] = root;
            follow_ordinals[pos] = ordinal;
            return;
        }
    }
#endif
__RT2_SUFFIX_WRITE__
}

// Both roots see the same necessary first-draw condition. Keep both tests ahead
// of the conditional writes, then let these roots die before the next pair.
void check_suffix_pair(uint64_t prefix, u64vec2 products, uint64_t shiftedLow, uint ordinal) {
#ifdef RT2_MAPPED_SOURCE
    uint64_t index = make_u64(batch.values[0],batch.values[1]) + uint64_t(ordinal);
    u64vec2 root = u64vec2(rt2_root(index), rt2_root(index + uint64_t(1156u)));
#else
    u64vec2 root = u64vec2(prefix) ^ (products + shiftedLow);
    root = u64vec2(rotl64(root.x, 23u), rotl64(root.y, 23u)) * prime2() + prime3();
__RT2_SUFFIX_AVALANCHE__
#endif
    bool first = __RT2_SUFFIX_PREDICATE__(root.x);
    bool second = __RT2_SUFFIX_PREDICATE__(root.y);
    if (first || batch.values[4u] == 2u) record_suffix_candidate(ordinal, root.x);
    if (second || batch.values[4u] == 2u) record_suffix_candidate(ordinal + 1156u, root.y);
}

void check_suffix_column(uint64_t prefix, u64vec2 first, u64vec2 second, uint low, uint firstOrdinal) {
    uint64_t shiftedLow = suffix_product(low) << 16u;
    check_suffix_pair(prefix, first, shiftedLow, firstOrdinal + low);
    check_suffix_pair(prefix, second, shiftedLow, firstOrdinal + low + 2u * 1156u);
}

bool check_four_suffix_tiles(uint group, uint offset, uint count, uint firstLow, uint64_t prefix) {
    const uint tileSize = 1156u;
    const uint fullLanes = (tileSize / 64u) * 64u;
    uint firstTile = group & ~3u;
    uint base = firstTile * tileSize;
    uint high = (offset / tileSize + firstTile) % tileSize;
    // Each of the four groups must see the same prefix and own a complete tile.
    // All four independently fall through to their own scalar tile at an edge.
    if ((firstTile == 0u && firstLow != 0u) || base + 4u * tileSize > count + firstLow ||
        high > tileSize - 4u) return false;

#ifdef N_DENSE_FOLLOW_UP
    // The guard above depends only on uniform batch and group data.
    if (gl_LocalInvocationID.x == 0u) follow_size = 0u;
    barrier();
#endif
    u64vec2 first = u64vec2(suffix_product(high), suffix_product(high + 1u));
    u64vec2 second = u64vec2(suffix_product(high + 2u), suffix_product(high + 3u));
    uint part = group & 3u;
    uint lane = gl_LocalInvocationID.x;
    for (uint low = part * 64u + lane; low < fullLanes; low += 4u * 64u)
        check_suffix_column(prefix, first, second, low, base - firstLow);
    // The four remaining columns belong to the next group in the round robin.
    if (part == (fullLanes / 64u) % 4u && lane < tileSize - fullLanes)
        check_suffix_column(prefix, first, second, fullLanes + lane, base - firstLow);
#ifdef N_DENSE_FOLLOW_UP
    barrier();
    uint limit = min(256u, follow_size);
    for (uint j = lane; j < limit; j += 64u)
        if (N_DENSE_FOLLOW_UP(follow_roots[j])) append_ordinal(follow_ordinals[j]);
#endif
    return true;
}
