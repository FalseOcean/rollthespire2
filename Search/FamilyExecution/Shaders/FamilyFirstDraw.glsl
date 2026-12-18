// Each observation starts its own named stream. Only xoshiro's s1 is
// needed for its first output. The stored offset skips the first SplitMix word.
bool family_first_draw(uint64_t root, uint at) {
    uint64_t state = root + make_u64(RT2_DRAW_WORD(at), RT2_DRAW_WORD(at + 1u));
    uint64_t word = splitmix_next(state);
    uint64_t m = (rotl64(word * uint64_t(5u), 7u) * uint64_t(9u)) >> 11u;
    for (uint i = 0u; i < RT2_DRAW_WORD(at + 2u); i++) {
        uint range = at + 3u + 4u * i;
        uint64_t low = make_u64(RT2_DRAW_WORD(range), RT2_DRAW_WORD(range + 1u));
        uint64_t high = make_u64(RT2_DRAW_WORD(range + 2u), RT2_DRAW_WORD(range + 3u));
        if (m >= low && m < high) return true;
    }
    return false;
}
