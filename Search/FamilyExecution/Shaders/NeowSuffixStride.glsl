    uint invocation = gl_GlobalInvocationID.x;
    uint first = (invocation / 64u) * 512u + invocation % 64u;
    uint count = batch.values[3u];
    if (first >= count) return;
    if (first == 0u) header.values[4u] = count;
#ifndef RT2_MAPPED_SOURCE
    uint position = prefix_hash_cache_value(0u) + first;
    uint row = position / PREFIX_HASH_BLOCK_SIZE;
    uint suffix = position - row * PREFIX_HASH_BLOCK_SIZE;
    uint highPair = suffix / 1156u;
    uint lowPair = suffix - highPair * 1156u;
    if (row >= prefix_hash_cache_value(1u)) { atomicExchange(header.values[3u], 1u); return; }
    uint64_t prefix = prefix_hash_cache_load(row);
    uint64_t upperProduct = suffix_product(highPair);
#endif
    for (uint lane = 0u; lane < 8u; lane++) {
        uint ordinal = first + lane * 64u;
__RT2_SUFFIX_CANDIDATE__
        if (lane == 7u || ordinal + 64u >= count) break;
#ifndef RT2_MAPPED_SOURCE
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
#endif
