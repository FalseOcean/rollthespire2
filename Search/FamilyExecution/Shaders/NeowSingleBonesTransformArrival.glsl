{
    uint observed = plan_value(85u);
#ifdef N_TRANSFORM_IDENTITY_CHECKPOINT
    // Of all possible partners only the other transformation relic changes this stream.
    uint partner = observed == 4u ? 19u : 4u; // Leafy Poultice / New Leaf.
#else
    if (a != observed && b != observed) return false;
    uint partner = a == observed ? b : a;
#endif
    uint row = observed * 5u;
    uint advance = conditions.values[__RT2_ARRIVALS__ + partner];
    RngState arrival = rng_initialize(root + plan_u64(37u));
    // Both pickup orders have the same arrival unless the real partner
    // itself transforms cards. Try each distinct arrival on the ordered pools.
    uint pinnedFirst = plan_value(12u);
    uint firstOrder = pinnedFirst != 255u && pinnedFirst != observed ? 1u : 0u;
    uint orders = pinnedFirst == 255u && advance != 0u ? 2u : 1u;
    for (uint order = firstOrder; order < firstOrder + orders; order++) {
        if (order != 0u)
            for (uint step = 0u; step < advance; step++) next_u64(arrival);
        RouteRngState state;
        state.transformations = arrival;
        bool match = observed == 4u // Leafy Poultice compares both transformed cards.
            ? execute_leafy_route(conditions.values[row], conditions.values[row+1u], conditions.values[row+2u], true, state)
            : execute_new_leaf_route(conditions.values[row+1u], true, state);
        if (match) {
#ifdef N_TRANSFORM_IDENTITY_CHECKPOINT
            if (order != 0u) {
                uint first, second;
                return pair_identity(root, rewards, first, second) && (first == partner || second == partner);
            }
#endif
            return true;
        }
    }
    return false;
}
