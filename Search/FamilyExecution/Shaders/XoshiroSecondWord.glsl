// Draw two needs only s0, the recovered s1 and s2.
uint64_t rt2_second_word(uint64_t seed, uint64_t b) {
    uint64_t a = splitmix_next(seed);
    seed += make_u64(0x7f4a7c15u, 0x9e3779b9u);
    uint64_t state = b ^ a ^ splitmix_next(seed);
    return rotl64(state * uint64_t(5u), 7u) * uint64_t(9u);
}
