#ifdef RT2_E_LOCAL_OPPORTUNITIES
bool matches_local_opportunity(uint64_t root, uint kind, uint pos) {
    rng_initialize(root + make_u64(event_plan_buffer.values[pos], event_plan_buffer.values[pos + 1u]));
    if (kind == 9u || kind == 10u) {
        uint count = event_plan_buffer.values[pos + 2u], wanted = event_plan_buffer.values[pos + 3u];
        if (kind == 9u) return next_int(count) == wanted;
#ifdef RT2_E_CHILD_SHUFFLE
        rng_initialize(next_u64());
#endif
        // Track the named doll through swaps until only the two offered slots remain.
        for (; count > 2u; count--) {
            uint removed = next_int(count);
            if (wanted == removed) return false;
            if (wanted == count - 1u) wanted = removed;
        }
        return true;
    }
    if (event_plan_buffer.values[pos + 3u] != 0u && next_int(3u) != 0u) return false;
    for (uint i = 0u; i < event_plan_buffer.values[pos + 2u]; i++) next_u64();
    uint mask = event_plan_buffer.values[pos + 4u], wanted = event_plan_buffer.values[pos + 6u];
    bool require_all = event_plan_buffer.values[pos + 5u] != 0u;
    uint64_t common_cutoff = make_u64(event_plan_buffer.values[pos + 7u], event_plan_buffer.values[pos + 8u]);
    uint64_t uncommon_cutoff = make_u64(event_plan_buffer.values[pos + 9u], event_plan_buffer.values[pos + 10u]);
    for (; mask != 0u; mask >>= 1u) {
        uint64_t roll = next_u64() >> 11u;
        uint rarity = roll < common_cutoff ? 0u : roll < uncommon_cutoff ? 1u : 2u;
        if ((mask & 1u) != 0u && (rarity == wanted) != require_all) return !require_all;
    }
    return require_all;
}
#endif

bool matches_trial_or_tinker(uint64_t root, uint player_slot, uint kind, uint pos) {
    rng_initialize(root + uint64_t(player_slot) + make_u64(event_plan_buffer.values[pos], event_plan_buffer.values[pos + 1u]));
    uint value = event_plan_buffer.values[pos + 2u];
    if (kind == 7u) return next_int(3u) == value;

    // Two of three survive. The very first swap identifies the excluded
    // option. The rider shuffle starts after one child seed or two old draws.
    uint rider = value % 4u;
#ifdef RT2_E_CHILD_SHUFFLE
    uint64_t type_seed = next_u64();
    uint64_t rider_seed = rider != 0u ? next_u64() : uint64_t(0u);
    rng_initialize(type_seed);
#endif
    if (next_int(3u) == value / 4u) return false;
    if (rider == 0u) return true;
#ifdef RT2_E_CHILD_SHUFFLE
    rng_initialize(rider_seed);
#else
    next_int(2u);
#endif
    return next_int(3u) != rider - 1u;
}

#ifdef E_KNOWN_FIRST
bool evaluate_event_results(uint64_t root, uint64_t first_word, uint64_t first_state) {
#else
bool evaluate_event_results(uint64_t root) {
#endif
    uint condition_count = event_plan_buffer.values[0u];
    uint player_slot = event_plan_buffer.values[2u];
    uint masks = 9u + condition_count * 2u;
    uint trash = event_plan_buffer.values[masks];
    if (trash != 1023u) {
        rng_initialize(root + uint64_t(player_slot) + make_u64(event_plan_buffer.values[3u], event_plan_buffer.values[4u]));
        if ((trash & (1u << next_int(10u))) == 0u) return false;
    }
    for (uint index = 0u; index < condition_count; ++index) {
        uint kind = event_plan_buffer.values[9u + index * 2u];
        uint target = event_plan_buffer.values[10u + index * 2u];
        if (kind == 7u || kind == 8u) {
            if (!matches_trial_or_tinker(root, player_slot, kind, target)) return false;
            continue;
        }
#ifdef RT2_E_LOCAL_OPPORTUNITIES
        if (kind >= 9u && kind <= 11u) {
            if (!matches_local_opportunity(root, kind, target)) return false;
            continue;
        }
#endif
        if (kind == 4u || kind == 5u || kind == 6u) {
            uint64_t event_hash = make_u64(event_plan_buffer.values[target], event_plan_buffer.values[target + 1u]);
            uint count = event_plan_buffer.values[target + 2u];
            uint prefix = event_plan_buffer.values[target + 3u];
            uint first;
#ifdef E_KNOWN_FIRST
            bool known = prefix == 0u && event_hash == E_KNOWN_FIRST;
            if (known) first = rt2_rank(first_word, count);
            else
#endif
            {
                rng_initialize(root + event_hash);
                if (prefix == 1u) next_int(19u);
                if (prefix == 2u && next_int(3u) != 2u) return false;
                first = next_int(count);
            }
            uint a = event_plan_buffer.values[target + 4u + first];
            if (kind == 6u) { if (a == 0u) return false; continue; }
            if (kind == 4u && a != 0u) continue;
            if (kind == 5u && a == 0u) return false;
            uint second;
#ifdef E_KNOWN_FIRST
            if (known) second = rt2_rank(rt2_second_word(root + event_hash, first_state), count);
            else
#endif
            second = next_int(count);
            uint b = event_plan_buffer.values[target + 4u + second];
            if (kind == 4u) { if (b == 0u) return false; }
            else if ((((a << 1u) | (a >> 1u)) & b) == 0u) return false;
        }
    }

    uint required = event_plan_buffer.values[masks + 1u];
    if (required != 0u) {
        rng_initialize(root + make_u64(event_plan_buffer.values[5u], event_plan_buffer.values[6u]));
#ifdef RT2_E_CHILD_SHUFFLE
        rng_initialize(next_u64());
#endif
        // Keep six out of nine. Only three positions ever leave the live set.
        for (uint tail = 8u; tail >= 6u; --tail) {
            uint pick = next_int(tail + 1u);
            if ((required & (1u << pick)) != 0u) return false;
            required |= ((required >> tail) & 1u) << pick;
        }
    }
    uint colorful_order[6];
    uint colorful_count = event_plan_buffer.values[1u];
    uint wanted = event_plan_buffer.values[masks + 2u];
    if (wanted != 0u) {
        uint64_t colorful_hash = make_u64(event_plan_buffer.values[7u], event_plan_buffer.values[8u]);
        rng_initialize(root + uint64_t(player_slot) + colorful_hash);
        for (uint index = 0u; index < colorful_count; ++index)
            colorful_order[index] = colorful_pool_buffer.ids[index];
        uint target_count = min(3u, colorful_count);
        while (colorful_count > target_count) {
            uint remove = next_int(colorful_count);
            for (uint index = remove; index + 1u < colorful_count; ++index)
                colorful_order[index] = colorful_order[index + 1u];
            colorful_count--;
        }
        for (uint i = 0u; i < colorful_count; ++i) wanted &= ~(1u << colorful_order[i]);
        if (wanted != 0u) return false;
    }
    return true;
}
