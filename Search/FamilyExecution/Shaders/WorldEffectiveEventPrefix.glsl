#define RT2_W_EFFECTIVE_EVENT_PREFIX

bool shuffle_event_prefix(uint offset, uint count) {
    uint eligible = data.v[offset];
    if (eligible == 0u) return false;
    uint first = data.v[offset + 1u], first_positions = data.v[offset + 2u];
    uint second = data.v[offset + 3u], second_positions = data.v[offset + 4u];
    uint rank = uint(bitCount(eligible));
    uint cursors = 3u;
    for (uint tail = count - 1u; tail > 0u; --tail) {
        uint selected = next_int(tail + 1u);
        uint bit = 1u << selected;
        if (((first | second) & bit) != 0u) {
            uint positions = (first & bit) != 0u ? first_positions : second_positions;
            // Cursor eligible -> rank - 1, otherwise rank. Both possibilities
            // must use the same skipped raw slot for the entire act.
            cursors &= positions >> (rank - 1u);
            if (cursors == 0u) return false;
        }
        rank -= (eligible >> selected) & 1u;
        // The selected position is the only live entry changed by this swap.
        eligible = bitfieldInsert(eligible, eligible >> tail, int(selected), 1);
        first = bitfieldInsert(first, first >> tail, int(selected), 1);
        second = bitfieldInsert(second, second >> tail, int(selected), 1);
    }
    return ((first & ~first_positions | second & ~second_positions) & 1u) == 0u &&
        (cursors & (2u - (eligible & 1u))) != 0u;
}

bool effective_event_prefix(uint offset, uint count) {
    u64vec4 parent = fork_world_shuffle();
    bool matched = shuffle_event_prefix(offset, count);
    restore_world_parent(parent);
    return matched;
}
