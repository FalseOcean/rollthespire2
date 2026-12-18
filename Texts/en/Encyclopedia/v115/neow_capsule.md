# Capsules: Contents, Relic Bags, and Pickup Order

{{relic-icon:SMALL_CAPSULE}} offers one relic reward. {{relic-icon:LARGE_CAPSULE}} directly obtains two relics in sequence, then adds one Basic Strike and one Basic Defend for the character. Either can come directly from Neow or through {{relic:NEOWS_BONES}}.

## Generating the Contents

The player's **Rewards RNG** rolls relic rarity, then the game pulls a legal relic from the front of the current bag for that rarity. Normal odds are **50% Common, 33% Uncommon, and 17% Rare**; exhausted bags or ineligible candidates require the bag's continuation rules. See [[why-predictable]] for the shared random principle.

Capsules consume relics from the bag. The initial list in Seed Analysis shows the order before pickup. When filtering personal relic order with an explicit capsule, RT2 deducts the relics you named. If you leave the Bones partner for Leafy Poultice open and validation chooses a capsule, the calculation continues with the relics that opening actually gives you. See [[relics|Relic Sequences]].

## Order Inside Bones

Suppose Bones gives **{{relic:KALEIDOSCOPE}} + a Capsule**. Taking Kaleidoscope first consumes Rewards RNG while generating cards, so the Capsule rolls rarity from the advanced state. The opposite order generates Capsule relics first. Their contents can differ.

Order matters when the earlier effect changes random state, the relic bag, or the deck that the later effect reads. An unrelated random draw is not automatically a Capsule offset.

## Pickup Assumptions and Later Effects

RT2 filters specified relics in direct and Bones Capsules using the relevant pickup order. **Small Capsule's reward can be skipped in the game; these content filters assume it is taken.** Large Capsule obtains both relics directly, adding its Basic cards after both relics' effects resolve.

Automatic pickup effects can also affect later rewards. {{relic-icon:WHETSTONE}} and {{relic-icon:WAR_PAINT}} upgrade cards. Specify these relics if you plan to claim them when filtering the final Curse. See [[neow-bones-curse]] and [[combat-rarity-relics]].
