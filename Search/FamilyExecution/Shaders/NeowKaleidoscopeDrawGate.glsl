// The packed inclusive intervals enclose all matching 53-bit draws. Their
// edge buckets and the actual shuffled character order are checked by roll_card.
uvec4 kaleidoscope_draw_bounds(uint offset) {
    return uvec4(conditions.values[offset], conditions.values[offset + 1u],
                 conditions.values[offset + 2u], conditions.values[offset + 3u]);
}

uint possible_kaleidoscope_group(inout RngState rewards, uvec4 a, uvec4 b) {
    uint found = 0u;
    for (uint item = 0u; item < 3u; item++) {
        uint rarity = uint(next_u64(rewards) >> 32u);
        uint rank = uint(next_u64(rewards) >> 32u);
        found |= uint(rarity - a.x <= a.y - a.x && rank - a.z <= a.w - a.z);
        found |= uint(rarity - b.x <= b.y - b.x && rank - b.z <= b.w - b.z) << 1u;
        next_u64(rewards);
    }
    return found;
}

bool kaleidoscope_draws_allow(uint64_t root) {
    uint offset = plan_value(10u);
    uvec4 a_rank = kaleidoscope_draw_bounds(offset);
    uvec4 b_rank = kaleidoscope_draw_bounds(offset + 4u);
    RngState card_rng = rng_initialize(root + plan_u64(33u));
    uint first = possible_kaleidoscope_group(card_rng, a_rank, b_rank);
    if (first == 0u) return false;
    uint second = possible_kaleidoscope_group(card_rng, a_rank, b_rank);
    return (((first << 1u) | (first >> 1u)) & second) != 0u;
}
