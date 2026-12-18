__RT2_SUFFIX_ROOT__
__RT2_SUFFIX_AVALANCHE__
#if N_DIRECT_FIRST_DRAW
        bool keep = direct_first_draw_matches(root);
#else
        RngState event_rng; uint curse_ordinal, curse;
#if N_LEAFY_PRE_GATE || N_TRANSFORM_META_OFFSET >= 0 || N_MODERN_TRANSFORM_GATE
        bool keep = leafy_pre_gate(root) && draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u;
#else
        bool keep = draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u;
#endif
#endif
        // Mode 2 returns every root to the CPU before the first player batch.
        if (keep || batch.values[4u] == 2u) {
__RT2_SUFFIX_WRITE__
        }
