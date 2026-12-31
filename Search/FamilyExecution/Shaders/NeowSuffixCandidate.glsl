#ifdef RT2_N_INPUT_LEAFY
        uint64_t root;
        bool accepted = rt2_interval_input(make_u64(batch.values[0],batch.values[1]) + uint64_t(ordinal),root);
#elif defined(RT2_MAPPED_SOURCE)
        uint64_t root = rt2_root(make_u64(batch.values[0],batch.values[1]) + uint64_t(ordinal));
#else
__RT2_SUFFIX_ROOT__
__RT2_SUFFIX_AVALANCHE__
#endif
#if N_DIRECT_FIRST_DRAW
        bool keep = direct_first_draw_matches(root);
#else
        RngState event_rng; uint curse_ordinal, curse;
#ifdef RT2_N_INPUT_LEAFY
        bool keep = accepted && draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u;
#elif N_LEAFY_PRE_GATE || N_TRANSFORM_META_OFFSET >= 0 || N_MODERN_TRANSFORM_GATE
        bool keep = leafy_pre_gate(root) && draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u;
#else
        bool keep = draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u;
#endif
#endif
        // Mode 2 returns every root to the CPU before the first player batch.
        if (keep || batch.values[4u] == 2u) {
__RT2_SUFFIX_WRITE__
        }
