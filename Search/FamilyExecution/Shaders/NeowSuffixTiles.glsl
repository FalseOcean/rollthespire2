    // All 34虏 lower character pairs in a tile share the prefix and upper product.
    const uint tileSize = 1156u;
    uint group = gl_WorkGroupID.x;
    uint count = batch.values[3u];
    if (group == 0u && gl_LocalInvocationID.x == 0u) header.values[4u] = count;
    uint offset = prefix_hash_cache_value(0u);
    uint firstLowPair = offset % tileSize;
    uint tileBase = group * tileSize;
    if (tileBase >= count + firstLowPair) return;
    uint upper = offset / tileSize + group;
    uint row = upper / tileSize;
    if (row >= prefix_hash_cache_value(1u)) { atomicExchange(header.values[3u], 1u); return; }
    uint64_t prefix = prefix_hash_cache_load(row);
__RT2_CHECK_FOUR_TILES__    uint64_t upperProduct = suffix_product(upper % tileSize);
    uint begin = group == 0u ? firstLowPair : 0u;
    uint end = min(tileSize, count + firstLowPair - tileBase);
    for (uint lowPair = begin + gl_LocalInvocationID.x; lowPair < end; lowPair += 64u) {
        uint ordinal = tileBase + lowPair - firstLowPair;
__RT2_SUFFIX_CANDIDATE__
