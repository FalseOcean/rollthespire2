__RT2_SUFFIX_ROOT__
__RT2_SUFFIX_AVALANCHE__
        RngState event_rng; uint curse_ordinal, curse;
#if N_LEAFY_PRE_GATE || N_TRANSFORM_META_OFFSET >= 0 || N_MODERN_TRANSFORM_GATE
        if (leafy_pre_gate(root) && draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u) {
#else
        if (draw_neow_curse(root,event_rng,curse_ordinal,curse) && (plan_value(69u)&(1u<<curse_ordinal))==0u) {
#endif
__RT2_SUFFIX_WRITE__
        }
