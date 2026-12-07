uint event_target_mask(uint64_t mantissa, uint kind) {
    uint64_t lower = make_u64(colorful_pool_buffer.ids[0], colorful_pool_buffer.ids[1]);
    uint64_t width = make_u64(colorful_pool_buffer.ids[2], colorful_pool_buffer.ids[3]);
    uint mask = uint(mantissa - lower < width);
    if (kind == 5u) {
        lower = make_u64(colorful_pool_buffer.ids[4], colorful_pool_buffer.ids[5]);
        width = make_u64(colorful_pool_buffer.ids[6], colorful_pool_buffer.ids[7]);
        mask |= uint(mantissa - lower < width) << 1u;
    }
    return mask;
}

uint64_t event_output_mantissa(uint64_t state1) {
    return (rotl64(state1 * uint64_t(5u), 7u) * uint64_t(9u)) >> 11u;
}

bool evaluate_event_results(uint64_t root) {
    // Packed transform kinds: 4 contains one card in two draws, 5 requires
    // both requested cards, 6 tests a single draw.
    uint kind = event_plan_buffer.values[9u], data = event_plan_buffer.values[10u];
    uint64_t seed = root + make_u64(event_plan_buffer.values[data], event_plan_buffer.values[data + 1u]);
    const uint64_t step = (uint64_t(0x9e3779b9u) << 32u) | uint64_t(0x7f4a7c15u);
    // xoshiro256** emits from s1. The second draw uses s1 ^ s0 ^ s2.
    uint64_t cursor = seed + step;
    uint64_t first_state = splitmix_next(cursor);
    uint first = event_target_mask(event_output_mantissa(first_state), kind);
    if (kind == 6u || (kind == 4u && first != 0u)) return first != 0u;
    if (kind == 5u && first == 0u) return false;
    uint64_t state0 = splitmix_next(seed);
    uint64_t state2 = splitmix_next(cursor);
    uint second = event_target_mask(event_output_mantissa(first_state ^ state0 ^ state2), kind);
    return kind == 4u ? second != 0u : (((first << 1u) | (first >> 1u)) & second) != 0u;
}
