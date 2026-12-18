# Neow: How Does the Opening Change Combat Rewards?

Combat rewards do not begin from a separate “first-combat seed” independent of your opening. They continue along Rewards RNG, and Neow is a likely consumer before combat one.

For example, {{relic-icon:KALEIDOSCOPE}} generates other characters' cards, {{relic-icon:HEFTY_TABLET}} generates a Rare card reward, and {{relic-icon:SMALL_CAPSULE}} and {{relic-icon:LARGE_CAPSULE}} roll relic rarities. These can advance Rewards before combat starts. Choosing another opening on the same seed can change the position read by combat one.

I want the combat filter to continue from your opening requirements. When you already require {{relic-icon:PRAYER_WHEEL}}, the useful question is: “With Prayer Wheel, which normal combat can give me the card I need?” It adds card rewards, so the answer cannot use the rules for an opening without it. Effects such as {{relic-icon:SILKEN_TRESS}} also show why counting RNG draws is not enough: we need the reward rules left by the opening.

## Continue From the Opening You Specify

Your specified Neow relics and results become inputs to later combat rewards. Relevant generation draws, modeled reward effects, and permitted Bones pickup orders must continue from the same opening. Opening and combat requirements cannot each use a different explanation and then be combined into a confirmed result.

“Do not choose unspecified extra results for you” refers to optional actions. If you require one Kaleidoscope card, RT2 proceeds by taking it and skipping the unspecified other group, rather than choosing an extra card for you. **Necessary consequences of a declared pickup are a different matter.** Automatic effects and reward changes caused by obtaining a relic do not cease to exist because you did not add another condition. See [[neow-capsule]] for the current immediate-effect coverage. Relevant effects the model cannot establish must remain uncertain, rather than weakening your original request. See [[neow-bones-curse]] for a concrete choice example.

## What If You Do Not Specify Neow?

By default, the search looks for an actual Neow opening that leaves combat rewards unchanged. Final validation checks the options offered on that seed. A neutral choice must preserve the reward RNG and the reward rules. For example, Prayer Wheel changes combat card rewards.

I originally intended to support only neutral openings here. I changed my mind because sometimes the card after combat is all you care about and you’re happy to follow the opening in the result.

If you are willing to choose an opening to reach your target, enable **Allow any playable opening route** in the Search section of RT2 Settings. Final validation looks for one route that satisfies all of your conditions together. This can take longer. When you select a specific opening, that selection always applies.

See [[neow]] for individual opening results, [[combat]] for the premise between combats, and [[combat-rarity-relics]] for reward relics.
