using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Effects;
using RolltheSpire2.Core.Effects.Snapshots;
using RolltheSpire2.Core.Events;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Neow;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.Rng;
using RolltheSpire2.Core.Transformation;
using RolltheSpire2.Core.World;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Compilation;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.FamilyExecution;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Selectivity;
using RolltheSpire2.Search.Semantics;
using RolltheSpire2.Tests.FastSearch;

internal static class TransformationAncientChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool pass, string description)
        {
            if (!pass) throw new InvalidOperationException(description);
            checks++;
        }

        var source = ProductionSearchReplay.Read<ProductionSearchReplayContext>(
            "tools/ProductionSearchHost/Corpus/v1/context.json").Context.Authority;
        var captured = source.EffectAuthority!;
        var initial = OpeningTransformationContinuation.Initial(captured);
        Check(initial is { StreamOffset: 0, BasicCount: 10, BasicStrikeDefendCount: 9 },
            "Ironclad can submit Bash to Astrolabe while Pandora uses nine eligible Strike/Defend instances");
        Check(OpeningTransformationContinuation.Initial(captured with { OrderedDeck = null }) is
            { StreamOffset: 0, BasicCount: null, BasicStrikeDefendCount: null }, "Missing deck leaves the clean cursor available");
        Check(OpeningTransformationContinuation.FromDeck(null, captured.OrderedDeck) is
            { StreamOffset: null, BasicStrikeDefendCount: 9 }, "Missing cursor leaves the observed materials available");

        var strike = captured.OrderedDeck!.First(card => card.IsStrike);
        var candidates = new[]
        {
            strike with { CardKey = new ModelKey("CARD", "CHECK_RARE"), Rarity = EffectCardRarity.Rare, PoolOrder = 4, CanUpgrade = false },
            strike with { CardKey = new ModelKey("CARD", "CHECK_COMMON"), Rarity = EffectCardRarity.Common, PoolOrder = 2 },
            strike with { CardKey = new ModelKey("CARD", "CHECK_UNCOMMON"), Rarity = EffectCardRarity.Uncommon, PoolOrder = 3 }
        };
        var invalid = candidates[0] with { CardKey = new ModelKey("CARD", "CHECK_MULTIPLAYER"), IsMultiplayerOnly = true, PoolOrder = 1 };
        var authority = captured with { TransformPool = [candidates[0], invalid, strike, candidates[1], candidates[2]] };
        var projector = TransformationRelicProjector.Capture(authority);
        Check(projector is not null, "Captured Standard character pool is usable");
        Check(TransformationRelicProjector.Capture(authority with { TransformPool = [invalid, strike] }) is null,
            "Missing eligible replacements stay Unknown");
        Check(TransformationRelicProjector.Capture(authority with
            { TransformPool = [candidates[0] with { PoolId = "other" }, candidates[1]] }) is null,
            "A different candidate pool cannot stand in for the initial Basic target pool");

        const ulong root = 0x35c5eedUL;
        IRuntimeProfile profile = Beta111Profile.Instance;
        var ordered = candidates.OrderBy(card => card.PoolOrder).ToArray();
        foreach (var (semantics, slot, streamRoot, stream) in new[]
                 {
                     (RngSemanticProfileId.Modern113, 0, root, "transformations"),
                     (RngSemanticProfileId.Modern113, 2, root + 2, "transformations"),
                     (RngSemanticProfileId.Modern110, 2, root, "niche")
                 })
        {
            var rng = new Xoshiro256StarStar(profile.DeriveNamedStreamSeed(streamRoot, stream));
            var expected = Enumerable.Range(0, 15).Select(_ => ordered[rng.NextInt(ordered.Length)]).ToArray();
            var pantry = projector!.Project(profile, root, slot, semantics, 0, 15, upgrade: false);
            Check(pantry.Select(card => card.CardKey).SequenceEqual(expected.Select(card => card.CardKey)) &&
                pantry.All(card => !card.Upgraded), $"Pandora follows ordered replacements with repeat draws for {semantics}/{slot}");
            var selected = projector.Project(profile, root, slot, semantics, 2, 3, upgrade: true);
            Check(selected.SequenceEqual(expected.Skip(2).Take(3).Select(card =>
                new TransformationRelicCard(card.CardKey, card.Rarity, card.CanUpgrade))),
                $"Astrolabe moves two cursor steps and upgrades each legal replacement for {semantics}/{slot}");
        }

        var single = TransformationRelicProjector.Capture(authority with { TransformPool = [candidates[0]] })!;
        Check(single.Project(profile, root, 0, RngSemanticProfileId.Modern113, 0, 1, upgrade: true).Single() ==
            new TransformationRelicCard(candidates[0].CardKey, EffectCardRarity.Rare, false),
            "Astrolabe preserves a non-upgradable generated Rare");
        Check(single.Project(profile, root, 0, RngSemanticProfileId.Modern113, 6, 0, upgrade: false).Length == 0,
            "A zero-material Pandora box generates no replacements");

        var modern = Beta110FastSearchFixtureAuthority.CreateBeta111(BaseGameModelKeys.Characters.Ironclad, 10, 0, 1, "0.113.1")
            .WithEffectAuthority(captured).WithWorldAuthority(source.WorldAuthority);
        var box = new ModelKey("RELIC", "PANDORAS_BOX");
        var astro = new ModelKey("RELIC", "ASTROLABE");
        foreach (var selected in new[] { BaseGameModelKeys.Relics.LeafyPoultice, BaseGameModelKeys.Relics.NeowsBones })
        {
            string seed = Enumerable.Range(0, 250).Select(i => i.ToString("D12")).First(s =>
                ModernNeowIdentityPredictor.PredictModernCore(s, modern, profile, true).RelicKeys.Contains(selected));
            ulong hash = profile.ComputeRootSeed(seed);
            if (!SeedPredictionRequest.TryCreate(seed, modern.Character, 10, 1, 0, modern, null, SeedPredictionDomainSelection.Neow,
                    false, out var request, out var error)) throw new InvalidOperationException(error.ToString());
            var facts = RuntimeProfileRegistry.Observe(new("0.113.1", "0.113.1", "beta", "fixture", true, ""), request!);
            var choice = facts.Neow!.Choices.Single(c => c.RelicKey == selected);
            SeedAncientTransformResult Read(ModelKey relic, int? slot = null, string route = "", int? count = null) =>
                SeedAncientTransformPredictor.Project(hash, request!, facts, relic, slot, route, count);
            var initialBox = Read(box);
            Check(initialBox.Status == SeedAncientTransformStatus.Ready && initialBox.Cards.Count == 10,
                "Pandora previews ten draws regardless of the nine starting Strikes and Defends");
            Check(Read(astro).Cards.Select(c => c.CardKey).SequenceEqual(initialBox.Cards.Take(3).Select(c => c.CardKey))
                && Read(astro).Cards.All(c => c.Upgraded), "Astrolabe uses the same initial prefix with upgrades");
            Check(Read(box, choice.SlotIndex, "absent route").Status == SeedAncientTransformStatus.OpeningUnavailable,
                "A stale selected route cannot silently use the initial sequence");
            var unresolved = Read(box, choice.SlotIndex, "absent route", 2);
            var empty = Read(box, choice.SlotIndex, "absent route", 0);
            Check(unresolved is { Status: SeedAncientTransformStatus.OpeningUnavailable, SupportsManualCount: true, PreviewCount: 2 } &&
                empty is { Status: SeedAncientTransformStatus.Ready, Cards.Count: 0, PreviewCount: 0, SupportsManualCount: true },
                "An unresolved pickup keeps the manual quantity available; zero materials require no transformation stream");
            if (selected == BaseGameModelKeys.Relics.NeowsBones)
            {
                Check(choice.BonesOutcome!.OriginalRoutes.Count > 0 && choice.BonesOutcome.OriginalRoutes.All(route =>
                    route.TransformationContinuation is not null), "Seed information retains each original Bones branch");
                Check(choice.OpeningRewardContinuations!.Routes.All(route =>
                    Read(box, choice.SlotIndex, route.Route.RouteId).Status != SeedAncientTransformStatus.OpeningUnavailable),
                    "Each route ID presented by the opening strip selects its matching Bones continuation");
                Check(Read(box, choice.SlotIndex).Status == SeedAncientTransformStatus.OpeningUnavailable,
                    "Selecting Bones alone leaves the acquisition branch unresolved");
            }
            else
            {
                string route = choice.OpeningRewardContinuations!.Routes.Single().Route.RouteId;
                var afterLeafy = Read(box, choice.SlotIndex, route);
                var expected = Read(box, count: 12).Cards.Skip(2).ToArray();
                Check(afterLeafy.PreviewCount == 10 && afterLeafy.Cards.SequenceEqual(expected),
                    "Selecting Leafy skips its two draws and still shows the full preview");
                foreach (int? remaining in new int?[] { null, 0, 2 })
                {
                    var depleted = choice with { TransformationContinuation = new(2, remaining, remaining) };
                    var partial = facts with { Neow = facts.Neow with { Choices = [depleted] } };
                    var pandora = SeedAncientTransformPredictor.Project(hash, request!, partial, box, choice.SlotIndex, route);
                    var astrolabe = SeedAncientTransformPredictor.Project(hash, request!, partial, astro, choice.SlotIndex, route);
                    Check(pandora.Cards.SequenceEqual(expected) && astrolabe.Cards.Count == 3 &&
                        astrolabe.Cards.Select(c => c.CardKey).SequenceEqual(expected.Take(3).Select(c => c.CardKey)),
                        "Unknown or depleted opening materials never suppress the next draws from a known cursor");
                }
                Check(Read(box, choice.SlotIndex, route, 2).Cards.SequenceEqual(initialBox.Cards.Skip(2).Take(2)) &&
                    Read(box, choice.SlotIndex, route, 0).Status == SeedAncientTransformStatus.Ready,
                    "Manual Pandora material count preserves the selected cursor, including zero");
            }
        }
        foreach (var oldEffects in new[] { captured, captured with { OrderedDeck = [] } })
        {
            const string seed = "6Q6B0U2XA308";
            var oldAuthority = source.WithEffectAuthority(oldEffects);
            if (!SeedPredictionRequest.TryCreate(seed, source.Character, 10, 1, 0, oldAuthority, null,
                    SeedPredictionDomainSelection.Neow, false, out var oldRequest, out var error)) throw new InvalidOperationException(error.ToString());
            var oldFacts = RuntimeProfileRegistry.Observe(new("0.111.0", "0.111.0", "beta", "fixture", true, ""), oldRequest!);
            var result = SeedAncientTransformPredictor.Project(profile.ComputeRootSeed(seed), oldRequest!, oldFacts, box, null, "");
            Check(result.Status == (oldEffects.OrderedDeck!.Count == 0 ? SeedAncientTransformStatus.Ready :
                SeedAncientTransformStatus.UnsupportedVersion) && result.Cards.Count == 0,
                "On 0.111 only zero eligible materials settles Pandora independently of the shared Niche stream");
        }
        CheckParty(box, astro, Check);
        CheckPartySearch(box, astro, Check);
        Console.WriteLine($"Transformation ancient checks passed ({checks}).");
        return TransformationAncientPrefilterChecks.Run();
    }

    private static OrdinarySearchData Data(string version) => OrdinarySearchData.TryGet(version, out var data)
        ? data : throw new InvalidOperationException("Missing ordinary party capture for " + version);

    private static void CheckParty(ModelKey box, ModelKey astro, Action<bool, string> check)
    {
        static SeedPredictionRevision Observe(RuntimeContextAuthoritySnapshot owner, string seed,
            bool sharedKnown = true, bool prepared = true)
        {
            if (!SeedPredictionRequest.TryCreate(seed, owner.Character, owner.Ascension, owner.PlayersCount,
                    owner.PlayerSlotIndex, owner, false, out var request, out var error))
                throw new InvalidOperationException(error.ToString());
            if (prepared)
            {
                var profile = Beta111Profile.Instance;
                ulong root = profile.ComputeRootSeed(seed);
                var shared = NeowEffectRngContext.CreateFromRootHash(profile, root, 0);
                request!.PartyOpeningChoices = PartyNeowProjection.ProjectChoices(request, root, shared.Niche,
                    shared.CombatPotionGeneration, sharedKnown, captureTransformationContinuation: true);
            }
            return new(request!, RuntimeProfileRegistry.Observe(
                new(owner.GameVersion, owner.GameVersion, "beta", "party-transform", true, ""), request!));
        }

        static NeowChoiceResult Choice(SeedPredictionRevision doc, ModelKey key) =>
            doc.Facts.Neow!.Choices.Single(c => c.RelicKey == key);
        static SeedAncientTransformResult Read(SeedPredictionRevision doc, ModelKey relic,
            NeowChoiceResult? choice = null, int? count = null, string? route = null) =>
            SeedAncientTransformPredictor.Project(Beta111Profile.Instance.ComputeRootSeed(doc.Facts.CanonicalSeed),
                doc.Request, doc.Facts, relic, choice?.SlotIndex,
                route ?? choice?.OpeningRewardContinuations?.Routes.FirstOrDefault()?.Route.RouteId ?? "", count);
        static IEnumerable<string> Entries(SeedAncientTransformResult result) => result.Cards.Select(c => c.CardKey.Entry);
        ModelKey[] duo = [BaseGameModelKeys.Characters.Silent, BaseGameModelKeys.Characters.Ironclad];
        var party = Data("0.115.0").Party(duo, 0);
        var ironclad = party.Players[1];
        const string seed = "000000000111";
        var second = Observe(ironclad, seed);
        var oyster = Choice(second, BaseGameModelKeys.Relics.NutritiousOyster);
        var darv = second.Facts.World!.Ancients.Single(a => a.Act == 2);
        check(darv.AncientKey.Entry == "DARV" && darv.OptionPrecision == PredictionPrecision.Partial &&
            darv.Options.Select(o => o.OptionKey.Entry).SequenceEqual(["PANDORAS_BOX", "ASTROLABE", "DUSTY_TOME"]),
            "The second seat can compare both Darv options despite the incomplete Tome detail");
        string[] expected = ["STONE_ARMOR", "SWORD_BOOMERANG", "TREMBLE", "THRASH", "FORGOTTEN_RITUAL",
            "CRUELTY", "PRIMAL_FORCE", "DEMONIC_SHIELD", "FEED"];
        var firstNine = Read(second, box, oyster, 9);
        check(Read(second, box, oyster) is { PreviewCount: 10, SupportsManualCount: true } &&
            Entries(firstNine).SequenceEqual(expected) && firstNine.Cards.All(c => !c.Upgraded),
            "P2 Pandora keeps multiplayer-only Demonic Shield in position eight and Tremble in position three");
        var upgraded = Read(second, astro, oyster);
        check(Entries(upgraded).SequenceEqual(expected.Take(3)) && upgraded.Cards.All(c => c.Upgraded),
            "P2 Astrolabe on Basic cards uses the same ordered prefix and upgrades it");
        var missingShared = Observe(ironclad, seed, sharedKnown: false);
        check(Read(missingShared, box, Choice(missingShared, oyster.RelicKey), 9).Cards.SequenceEqual(firstNine.Cards),
            "Unknown shared opening streams do not suppress Modern113 personal transformations");
        var first = Observe(party.Players[0], seed);
        check(Read(second with { Facts = first.Facts }, box, oyster).Status == SeedAncientTransformStatus.ContextUnavailable,
            "Another seat's observations cannot be reused for this request");

        var effects = ironclad.EffectAuthority!;
        var reduced = Observe(ironclad.WithEffectAuthority(effects with
        {
            TransformPool = effects.TransformPool!.Where(c => c.CardKey.Entry is not ("BLOOD_WALL" or "TEAR_ASUNDER" or "INFERNO")).ToArray()
        }), seed);
        check(Entries(Read(reduced, astro, Choice(reduced, oyster.RelicKey))).SequenceEqual(["STOMP", "STONE_ARMOR", "TREMBLE"]),
            "Removing the second player's locked epoch shifts results even for cards still available");
        var noPool = Observe(ironclad.WithEffectAuthority(effects with { TransformPool = null }), seed);
        check(Read(noPool, astro, Choice(noPool, oyster.RelicKey)).Status == SeedAncientTransformStatus.PoolUnknown &&
            Read(noPool, box, oyster, 0, "stale") is { Status: SeedAncientTransformStatus.Ready, Cards.Count: 0 },
            "A missing pool prevents card identities but a zero-count box needs neither pool nor cursor");
        var failed = second with { Facts = second.Facts with { Neow = new([], PredictionPrecision.Unknown, SeedDomainEvaluationStatus.Unknown) } };
        check(Read(failed, astro).Status == SeedAncientTransformStatus.OpeningUnavailable,
            "Failure to read the opening cannot silently select the clean stream");
        var noDeck = Observe(ironclad.WithEffectAuthority(effects with { OrderedDeck = null }), "000000000552");
        check(Read(noDeck, astro, Choice(noDeck, BaseGameModelKeys.Relics.LeafyPoultice)).Status ==
                SeedAncientTransformStatus.StreamUnknown &&
            Entries(Read(noDeck, astro, Choice(noDeck, oyster.RelicKey))).SequenceEqual(["DEMON_FORM", "PILLAGE", "PYRE"]),
            "An unknown deck hides Leafy Poultice's cursor without suppressing Oyster's independent preview");
        var capsule = Observe(ironclad, "000000000000");
        check(OpeningTransformationContinuation.HasNativeCapsuleCursor(ironclad) &&
            Choice(capsule, BaseGameModelKeys.Relics.LargeCapsule).TransformationContinuation?.StreamOffset == 0,
            "Ordinary P2 Large Capsule leaves the personal transformation stream intact");

        foreach (bool prepared in new[] { true, false })
        {
            var doc = Observe(ironclad, "000000000552", prepared: prepared);
            var leafy = Choice(doc, BaseGameModelKeys.Relics.LeafyPoultice);
            var after = Read(doc, box, leafy, 7);
            var oysterStars = Read(doc, astro, Choice(doc, oyster.RelicKey));
            var leafyStars = Read(doc, astro, leafy);
            check(Entries(oysterStars).SequenceEqual(["DEMON_FORM", "PILLAGE", "PYRE"]) &&
                Entries(leafyStars).SequenceEqual(["PYRE", "IMPERVIOUS", "DISMANTLE"]) &&
                oysterStars.Cards.Concat(leafyStars.Cards).All(c => c.Upgraded),
                "P2's identical first battle does not merge Oyster and Poultice transformation cursors");
            check(leafy.TransformationContinuation is { StreamOffset: 2, BasicStrikeDefendCount: 7 } &&
                Entries(after).SequenceEqual(["PYRE", "IMPERVIOUS", "DISMANTLE", "TANK", "BREAKTHROUGH", "SECOND_WIND", "CINDER"]),
                "P2 Leafy Poultice consumes two draws before Pandora, including when replaying prepared party choices");
            check(Entries(Read(doc, box, Choice(doc, oyster.RelicKey), 9)).SequenceEqual(
                    new[] { "DEMON_FORM", "PILLAGE" }.Concat(Entries(after))),
                "Switching the selected opening changes both relic previews independently of preview length");
        }
        var leafDoc = Observe(ironclad, "000000002720");
        var leaf = Choice(leafDoc, BaseGameModelKeys.Relics.NewLeaf);
        check(Entries(Read(leafDoc, astro, leaf)).SequenceEqual(["DARK_EMBRACE", "FEED", "HOWL_FROM_BEYOND"]),
            "The second seat's New Leaf consumes one personal transformation");
        var bonesDoc = Observe(ironclad, "000000000383");
        var bones = Choice(bonesDoc, BaseGameModelKeys.Relics.NeowsBones);
        var routes = bones.BonesOutcome!.OriginalRoutes;
        check(routes.Count >= 2 && routes.All(r => r.TransformationContinuation?.StreamOffset == 3 &&
            Entries(Read(bonesDoc, box, bones, 6, r.RouteId)).FirstOrDefault() == "BLOOD_WALL") &&
            Read(bonesDoc, box, bones, 6, "stale").Status == SeedAncientTransformStatus.OpeningUnavailable,
            "Both real P2 Bones orders consume three draws without accepting a stale order");

        foreach (var (version, card) in new[] { ("0.113.1", "DISLIKE_YOU"), ("0.115.0", "ECSTASY") })
        {
            var four = Data(version).Party([BaseGameModelKeys.Characters.Regent, BaseGameModelKeys.Characters.Necrobinder,
                BaseGameModelKeys.Characters.Defect, BaseGameModelKeys.Characters.Fool], 10);
            check(Entries(Read(Observe(four.Players[3], "000000000039"), astro)).FirstOrDefault() == card,
                "P4 Fool uses the version's own ordered multiplayer pool on " + version);
        }
        foreach (string version in new[] { "0.111.0", "0.111.1" })
        {
            var legacy = Observe(Data(version).Party(duo, 0).Players[1], "000000000103");
            var oldChoice = legacy.Facts.Neow!.Choices.First();
            check(Read(legacy, astro, oldChoice) is { Status: SeedAncientTransformStatus.UnsupportedVersion, Cards.Count: 0 } &&
                Read(legacy, box, oldChoice, 9) is { Status: SeedAncientTransformStatus.UnsupportedVersion, SupportsManualCount: true } &&
                Read(legacy, box, oldChoice, 0) is { Status: SeedAncientTransformStatus.Ready, Cards.Count: 0 },
                "A legacy party's unknown shared Niche history blocks nonempty draws only on " + version);
        }
    }

    private static void CheckPartySearch(ModelKey box, ModelKey astro, Action<bool, string> check)
    {
        ModelKey[] duo = [BaseGameModelKeys.Characters.Silent, BaseGameModelKeys.Characters.Ironclad];
        static SearchContext Context(RuntimeContextAuthoritySnapshot owner, OrderedPartyAuthority? party = null) =>
            new(owner.ProfileId, owner.Character.CharacterKey, owner.Ascension, owner,
                new(owner.GameVersion, owner.GameVersion, "beta", "party-darv", true, ""), SearchEvaluationAssumptions.BroadDefault)
            { Party = party };
        var party = Data("0.115.0").Party(duo, 0);
        var context = Context(party.Players[0], party);
        var solo = Context(Data("0.115.0").Solo(duo[1], 0));
        var profile = Beta111Profile.Instance;
        static SearchQuery Table(SearchQuery? first, SearchQuery second) => SearchQuery.Empty with
        {
            Players = [new(0, ModelKeySetFilter.Empty) { Conditions = first ?? SearchQuery.Empty },
                new(1, ModelKeySetFilter.Empty) { Conditions = second }]
        };
        SearchQuery Target(ModelKey relic, string card, int act = 2, int count = 9, int copies = 1)
        {
            var cards = Enumerable.Repeat(new ModelKey("CARD", card), copies).ToArray();
            const TransformationAggregatePredicate contains = TransformationAggregatePredicate.ContainsMultiset;
            return SearchQuery.Empty with
            {
                AncientBranches = [new(act, new("EVENT", "DARV"), [relic], [])],
                TransformationAggregate = new(TransformationOpening.None, TransformationPickupOrder.Any,
                    false, false, false, contains, 0, cards)
                {
                    AncientSource = relic == box ? TransformationAncientSource.PandorasBox : TransformationAncientSource.Astrolabe,
                    AncientAct = act, PandoraAutomaticCount = relic == box ? count : 0,
                    ResultRequirements = [new(["A." + relic.Entry], contains, 0, cards)]
                }
            };
        }
        PreparedSearch Prepare(SearchQuery query, string seed, SearchContext? source = null)
        {
            var result = SearchPreparationCompiler.Compile(SearchCompiler.Compile(query, source ?? context), new(seed, 1, 1, 1));
            return result.Plan ?? throw new InvalidOperationException(result.Issue);
        }
        ProductionExactSearchResult Verify(string seed, SearchQuery query, SearchDisposition expected,
            SearchContext? source = null, bool fast = false)
        {
            var plan = Prepare(query, seed, source);
            var verdict = ProductionExactSearchEvaluator.EvaluateCandidate(plan.Model,
                TrustedRootHashInput.FromCanonicalSeed(profile, seed));
            check(verdict.Evaluation.Disposition == expected,
                $"Darv {seed}: expected {expected}, got {verdict.Evaluation.Disposition} {verdict.Evaluation.FailureCode}");
            if (fast) CheckCpu(plan, seed, check);
            return verdict;
        }
        const SearchDisposition match = SearchDisposition.Match, miss = SearchDisposition.NoMatch;
        const string menu = "000000000111";
        var shield = Target(box, "DEMONIC_SHIELD");
        var tremble = Target(astro, "TREMBLE");
        Verify(menu, Table(null, shield), match, fast: true);
        Verify(menu, Table(null, Target(box, "DEMONIC_SHIELD", count: 7)), miss);
        Verify(menu, Table(null, Target(astro, "TREMBLE", copies: 2)), miss);
        Verify(menu, Table(Target(box, "SHADOW_STEP", count: 10, copies: 2), tremble), match, fast: true);
        Verify(menu, Table(Target(astro, "KNIFE_TRAP"), shield), miss);
        Verify("000000000201", Table(Target(astro, "HAND_TRICK"), Target(box, "PERFECTED_STRIKE")), match, fast: true);
        // Native 0.115.0 GenerateRooms + Darv choices, in seat order. These
        // are each player's third replacement with the initial deck intact.
        var four = Data("0.115.0").Party([.. duo, BaseGameModelKeys.Characters.Defect, BaseGameModelKeys.Characters.Fool], 0);
        SearchQuery[] seats = [Target(box, "LEADING_STRIKE", count: 10), tremble,
            Target(box, "TEMPEST", count: 8), Target(astro, "MOURNING_BLOW")];
        Verify("0000000002SK", SearchQuery.Empty with { Players = seats.Select((local, i) =>
            new PlayerOfferQuery(i, ModelKeySetFilter.Empty) { Conditions = local }).ToArray() },
            match, Context(four.Players[0], four), fast: true);
        // P1 would roll the right Basic replacements. An OR menu or an implicit
        // option still has to supply Astrolabe to P1 in this act.
        var unavailable = Target(astro, "KNIFE_TRAP");
        Verify(menu, Table(unavailable with { AncientBranches = [new(2, new("EVENT", "DARV"), [box, astro], [])] }, shield), miss);
        Verify(menu, Table(unavailable with { AncientBranches = [] }, shield), miss);
        var bones = Target(box, "PERFECTED_STRIKE", count: 6) with
        {
            OpeningRoute = new(BaseGameModelKeys.Relics.NeowsBones),
            OpeningRouteRelicRequirement = new(BaseGameModelKeys.Relics.NeowsBones,
                [BaseGameModelKeys.Relics.NewLeaf, BaseGameModelKeys.Relics.LeafyPoultice])
        };
        Verify("000000000383", Table(null, bones), match, fast: true);
        var single = Target(box, "FLAME_BARRIER", count: 7) with
        {
            OpeningRoute = bones.OpeningRoute,
            OpeningRouteRelicRequirement = new(BaseGameModelKeys.Relics.NeowsBones, [BaseGameModelKeys.Relics.LeafyPoultice])
        };
        // The single-pick search premise counts two declared rolls, while the
        // actual pair in both orders above consumes three and leaves six Basics.
        Verify("000000000383", Table(null, single), match, fast: true);
        Verify("000000000383", Table(null, Target(box, "FLAME_BARRIER", count: 6) with
            { OpeningRoute = bones.OpeningRoute, OpeningRouteRelicRequirement = bones.OpeningRouteRelicRequirement }), miss);

        SearchQuery RequireBattle(SearchQuery target, string card, bool any) => target with
        {
            CombatCardRewards = new(1, CombatRewardSequenceOrderMode.Ordered, [new ModelKey("CARD", card)]),
            AllowAnyCombatRewardOpening = any
        };
        SearchQuery RewardBox(string card, string firstBattle, bool any = true, int baseline = 9, int? manual = null)
        {
            var target = RequireBattle(Target(box, card, 3, baseline), firstBattle, any);
            return target with { TransformationAggregate = target.TransformationAggregate! with { PandoraCountOverride = manual } };
        }
        static SearchQuery AllCards(SearchQuery query, string cards, bool remainingRare = false)
        {
            var targets = cards.Split(' ').Select(card => new ModelKey("CARD", card)).ToArray();
            var predicate = remainingRare ? TransformationAggregatePredicate.ContainsMultisetAndRemainingRare :
                TransformationAggregatePredicate.ContainsMultiset;
            return query with { TransformationAggregate = query.TransformationAggregate! with {
                Predicate = predicate, TargetMultiset = targets, ResultRequirements = [new(["A.PANDORAS_BOX"], predicate, 0, targets)]
            } };
        }
        var leafy = BaseGameModelKeys.Relics.LeafyPoultice;
        foreach (bool any in new[] { false, true })
        {
            // Both real P2 openings give Sword Boomerang, only Leafy gives
            // Dismantle. Only Leafy gives the solo Thunderclap reward.
            var second = RequireBattle(Target(astro, "DISMANTLE", 3), "SWORD_BOOMERANG", any);
            const string duoSeed = "000000000552";
            var actual = Verify(duoSeed, Table(null, second), match, fast: true);
            check(actual.Facts!.Party!.Transactions.Any(t => t.Slot == 1 && t.Option == leafy),
                "The successful party transaction must name the actual P2 opening");
            Verify(duoSeed, Table(null, second with { OpeningRoute = new(BaseGameModelKeys.Relics.NutritiousOyster) }), miss);
            var humidifier = SearchQuery.Empty with { OpeningRoute = new(new("RELIC", "STONE_HUMIDIFIER")) };
            foreach (var (opening, card) in new[] { (BaseGameModelKeys.Relics.NutritiousOyster, "PILLAGE"), (leafy, "DISMANTLE") })
            {
                var pinned = RequireBattle(Target(astro, card, 3), "SWORD_BOOMERANG", any) with
                {
                    OpeningRoute = new(opening),
                    CombatCardExclusion = new(1, [new("CARD", "SWORD_BOOMERANG"), new("CARD", "EVIL_EYE"), new("CARD", "TRUE_GRIT")])
                        { Mode = CombatCardCollectionMode.Whitelist }
                };
                Verify(duoSeed, Table(humidifier, pinned), match, fast: true);
            }

            // Native 0.115.0: choose the opening, generate the first normal reward,
            // then take Darv's box with no other source of Strikes or Defends.
            const string sword = "SWORD_BOOMERANG";
            var seven = AllCards(RewardBox("CINDER", sword, any),
                "PYRE IMPERVIOUS DISMANTLE TANK BREAKTHROUGH SECOND_WIND CINDER", remainingRare: true);
            Verify(duoSeed, Table(null, seven), match, fast: true);
            Verify(duoSeed, Table(null, RewardBox("JUGGLING", sword, any)), miss);
            Verify(duoSeed, Table(null, RewardBox("IRON_WAVE", sword, any)), miss);
            Verify("000000000046", Table(null, RewardBox("DEMONIC_SHIELD", "ANGER", any)), any ? match : miss);
            Verify("000000000046", Table(null, RewardBox("EXPECT_A_FIGHT", "ANGER", any)), any ? match : miss);
            Verify("0000000000HB", RewardBox("BULLY", "POMMEL_STRIKE", any), match, solo, fast: true);
            Verify("0000000000HB", RewardBox("BLOODLETTING", "POMMEL_STRIKE", any), miss, solo);
            Verify("0000000000SJ", RewardBox("EXPECT_A_FIGHT", "TWIN_STRIKE", any), any ? match : miss, solo);

            const string soloSeed = "000000000046";
            var together = RequireBattle(Target(astro, "TEAR_ASUNDER", 3), "THUNDERCLAP", any);
            var proof = Verify(soloSeed, together, match, solo, fast: true).Evaluation;
            check(proof.Evidence.Any(e => e.Code == "TransformationAggregateMatched" &&
                e.AcquisitionOrder?.SequenceEqual([leafy]) == true) &&
                proof.Witnesses.All(w => w.AcquisitionOrder.SequenceEqual([leafy])),
                "A reward-neutral opening can still consume two transformation draws");
            Verify(soloSeed, RequireBattle(Target(astro, "CRUELTY", 3), "THUNDERCLAP", any), miss, solo);
            Verify(soloSeed, RequireBattle(Target(astro, "CRUELTY", 3), "TAUNT", any), any ? match : miss, solo);
            if (!any)
            {
                var unresolved = new EventResultSearchCondition(EventResultConditionKind.AromaOfChaosInitialBasicTransform,
                    new("CARD", "FEED")) { MorphicGroveScenario = new(solo.Authority, new("Conditional", true, false, null)
                        { InitialBasicCaptureIssue = "EventTransform.LegalInitialBasicsRequired:1" }, []) };
                Verify(soloSeed, together with { EventResultConditions = [unresolved] }, SearchDisposition.Unknown, solo);
                Verify(soloSeed, RequireBattle(Target(astro, "CRUELTY", 3), "THUNDERCLAP", false) with
                    { EventResultConditions = [unresolved] }, miss, solo);
            }
        }
        // Explicit openings are already included in the saved automatic count.
        // A manual count is absolute even when the actual stream has advanced.
        Verify("000000000552", Table(null, RewardBox("CINDER", "SWORD_BOOMERANG", baseline: 7) with
            { OpeningRoute = new(leafy) }), match, fast: true);
        Verify("000000000552", Table(null, RewardBox("JUGGLING", "SWORD_BOOMERANG", manual: 9)), match, fast: true);
        Verify("000000000046", Table(null, RewardBox("EXPECT_A_FIGHT", "ANGER", manual: 9)), miss);
        Verify("000000000046", Table(null, RewardBox("RAGE", "ANGER", baseline: 0)), match, fast: true);
        Verify("000000000046", Table(null, RewardBox("MOLTEN_FIST", "ANGER", baseline: 0)), miss);
        // A missing reward pool on P1 blocks the shared continuation. It cannot
        // put Large Capsule on P2's 552 menu, change P2's transform cursor or
        // add Silent-only cards and potions to a vanilla Ironclad reward.
        var missing = party.Players[0].WithEffectAuthority(party.Players[0].EffectAuthority! with
            { CharacterRewardPool = null, CharacterRewardPoolExact = false, CharacterRewardIdentityPoolExact = false });
        var owner = party.Players[1];
        var fx = owner.EffectAuthority!;
        var first = RequireBattle(SearchQuery.Empty, "FLICK_FLACK", false);
        void Pending(string seed, SearchQuery second, SearchDisposition expected, RuntimeContextAuthoritySnapshot? target = null)
        {
            var partial = new OrderedPartyAuthority([missing, target ?? owner], party.UnlockProvenance, party.World, party.UnlockSources);
            Verify(seed, Table(first, second), expected, Context(missing, partial));
        }
        const SearchDisposition pending = SearchDisposition.Unknown;
        const string noCapsule = "000000000552", capsule = "000000000046";
        var tenth = RewardBox("JUGGLING", "SWORD_BOOMERANG");
        Pending(noCapsule, tenth, miss);
        Pending(noCapsule, RewardBox("JUGGLING", "SWORD_BOOMERANG", manual: 9), pending);
        Pending(noCapsule, RewardBox("CINDER", "SWORD_BOOMERANG"), pending);
        Pending(capsule, RewardBox("EXPECT_A_FIGHT", "ANGER"), pending);
        Pending(capsule, RewardBox("EXPECT_A_FIGHT", "ANGER", manual: 9), miss);
        Pending(capsule, RewardBox("EXPECT_A_FIGHT", "ANGER", any: false), miss);
        var missingMenu = new RuntimeContextAuthoritySnapshot(owner.Character, owner.Ascension, 1, 2, owner.NoRunModifiers,
            false, owner.AllCharacterCardPoolsUnlocked, owner.UnlockedCommonCards, owner.UnlockedUncommonCards,
            owner.GameVersion, owner.ProfileId, owner.IsVanilla, owner.SourceModId, owner.SourceAssembly, owner.SourceAuthority,
            owner.Completeness, owner.ResolutionStatus, fx, owner.WorldAuthority, owner.PredictionGameMode,
            owner.PredictionGameModeAuthority, owner.SupportEvidence, owner.AvailableCardIdentities);
        Pending(noCapsule, tenth, SearchDisposition.Unsupported, missingMenu);
        var foreignCard = RequireBattle(SearchQuery.Empty, "BACKFLIP", true);
        var foreignPotion = SearchQuery.Empty with { CombatPotionRewards = new(1, CombatRewardSequenceOrderMode.Ordered,
            [new(CombatPotionSlotRequirement.DropSpecific, new ModelKey("POTION", "POISON_POTION"))]) };
        var incompleteCards = owner.WithEffectAuthority(fx with { CharacterRewardPool = null, CharacterRewardPoolExact = false });
        var incompletePotions = owner.WithEffectAuthority(fx with { PotionPool = null, PotionPoolExact = false });
        Pending(menu, foreignCard, miss);
        Pending(menu, foreignCard, miss, incompletePotions);
        Pending(menu, foreignCard, pending, incompleteCards);
        Pending(menu, foreignPotion, miss, incompleteCards);
        Pending(menu, foreignPotion, pending, incompletePotions);
        Pending(menu, RequireBattle(SearchQuery.Empty, "DEMONIC_SHIELD", true), pending);
        Pending(menu, foreignCard, pending, owner.WithEffectAuthority(fx with { StartingRelics = [new("RELIC", "PRISMATIC_GEM")] }));
        Pending(menu, foreignCard, pending, owner.WithEffectAuthority(fx with { SourceAuthority = SourceAuthority.ModdedRuntimeBestEffort }));
        var foreignSet = new CombatCardExclusionSearchCondition(1, [new("CARD", "BACKFLIP")])
            { Mode = CombatCardCollectionMode.AnyOffered };
        Pending(menu, SearchQuery.Empty with { CombatCardExclusion = foreignSet }, miss);
        Pending(menu, SearchQuery.Empty with { CombatCardExclusion = foreignSet with
            { CardKeys = [.. foreignSet.CardKeys, new("CARD", "MISSING")] } }, pending);
        Pending(menu, SearchQuery.Empty with { CombatCardExclusion = new(1,
            [.. fx.CharacterRewardPool!.Select(card => card.CardKey), new("CARD", "MISSING")]) }, miss);
        Pending(menu, SearchQuery.Empty with { CombatCardExclusion = foreignSet with
            { Mode = CombatCardCollectionMode.Whitelist } }, miss);
        var oldCard = new NormalCombatRewardSearchCondition(1, new(foreignSet.CardKeys, [], []),
            NormalCombatPotionRequirement.Any, ModelKeySetFilter.Empty, null, null);
        Pending(menu, SearchQuery.Empty with { LegacyCombatRewardConstraints = [oldCard] }, miss);
        Pending(menu, SearchQuery.Empty with { LegacyCombatRewardConstraints = [oldCard with
            { Cards = new([.. foreignSet.CardKeys, new("CARD", "ANGER")], [], []) }] }, pending);
        Pending(menu, SearchQuery.Empty with { LegacyCombatRewardConstraints = [oldCard with { Cards = ModelKeySetFilter.Empty,
            Potions = new([new("POTION", "POISON_POTION")], [], []) }] }, miss);
        var eleven = AllCards(RewardBox("EXPECT_A_FIGHT", "ANGER"),
            "IMPERVIOUS RAGE MOLTEN_FIST HEMOKINESIS DEMON_FORM THRASH COLOSSUS FLAME_BARRIER CONFLAGRATION DEMONIC_SHIELD EXPECT_A_FIGHT");
        Verify("000000000046", Table(null, eleven), match, fast: true);
        var soloEleven = AllCards(RewardBox("EXPECT_A_FIGHT", "TWIN_STRIKE"),
            "FIGHT_ME FEEL_NO_PAIN HAVOC AGGRESSION SPITE ASHEN_STRIKE PACTS_END STONE_ARMOR INFERNO HEMOKINESIS EXPECT_A_FIGHT");
        Verify("0000000000SJ", soloEleven with { CustomRun = new("Standard", []) }, match, solo);
        Verify("0000000000SJ", RewardBox("BURNING_PACT", "TWIN_STRIKE", baseline: 11) with
            { OpeningRoute = new(BaseGameModelKeys.Relics.LargeCapsule) }, miss, solo);
        // Historical automatic estimates stay authoritative even when they
        // differ from the starting deck captured for the current check.
        Verify("0000000000SJ", RewardBox("HEMOKINESIS", "TWIN_STRIKE", baseline: 8), match, solo);
        Verify("0000000000SJ", RewardBox("EXPECT_A_FIGHT", "TWIN_STRIKE", baseline: 8), miss, solo);
        var collection = soloEleven with { CombatCardRewards = null,
            CombatCardExclusion = new(1, [new("CARD", "TWIN_STRIKE")]) { Mode = CombatCardCollectionMode.AnyOffered } };
        Verify("0000000000SJ", collection, match, solo, fast: true);
        check(CombatRewardProbabilityEstimator.EstimateOptimizedConditions(SearchSelectivityInput.From(
            SearchCompiler.Compile(collection, solo))).Probability == 1, "A collection-only sieve must not lose the opening premise");
        var elevenCards = soloEleven.TransformationAggregate!;
        // A conditional earlier event already reduced the automatic baseline to
        // eight. Its captured single-card pool supplies the eleventh card here.
        var basic = new MorphicGroveCard(new("CARD", "STRIKE_IRONCLAD"), "IRONCLAD", "Attack", "Basic", 0, 1, true, true, null);
        var replacement = basic with { CardKey = new("CARD", "EXPECT_A_FIGHT"), Rarity = "Common" };
        var withEvent = elevenCards with
        {
            PandoraAutomaticCount = 8, Symbiote = true,
            EventScenario = new(solo.Authority, new("Conditional", true, false, null), [new("basic:0", basic, [replacement])]),
            ResultRequirements = [elevenCards.ResultRequirements[0] with { Sources = ["A.PANDORAS_BOX", "E.SYMBIOTE"] }]
        };
        Verify("0000000000SJ", soloEleven with { TransformationAggregate = withEvent }, match, solo, fast: true);
        Verify("0000000000SJ", soloEleven with { TransformationAggregate = withEvent with {
            ResultRequirements = [.. withEvent.ResultRequirements, new(["A.PANDORAS_BOX"],
                TransformationAggregatePredicate.ContainsMultiset, 0, [replacement.CardKey])]
        } }, miss, solo);
        foreach (var invalid in new[] { soloEleven with { CombatCardRewards = null },
            soloEleven with { AllowAnyCombatRewardOpening = false },
            soloEleven with { CustomRun = new("Standard", [new("VINTAGE")]) },
            soloEleven with { OpeningRoute = new(leafy) },
            soloEleven with { LegacyNeow = soloEleven.LegacyNeow with { NeowRelics = new([leafy], [], []) } },
            soloEleven with { LegacyNeow = soloEleven.LegacyNeow with { NeowRelics = new([], [leafy], []) } },
            soloEleven with { NeowOfferWhitelist = new([leafy, BaseGameModelKeys.Relics.NewLeaf, BaseGameModelKeys.Relics.NutritiousOyster]) },
            soloEleven with { TransformationAggregate = elevenCards with { PandoraCountOverride = 9 } },
            soloEleven with { TransformationAggregate = withEvent with { ResultRequirements = elevenCards.ResultRequirements } },
            soloEleven with { TransformationAggregate = elevenCards with { PandoraAutomaticCount = 8 } } })
        {
            bool rejected = false;
            try { SearchCompiler.Compile(invalid, solo); }
            catch (ArgumentException e) when (e.Message == "TransformationAggregate.InvalidPredicate") { rejected = true; }
            check(rejected, "Only a possible unpinned +2 opening can extend the saved count");
        }
        foreach (string version in new[] { "0.111.0", "0.111.1" })
        {
            var oldParty = Data(version).Party(duo, 0);
            var legacy = Context(oldParty.Players[0], oldParty);
            Verify("000000000103", Table(null, Target(astro, "TREMBLE", 3)), SearchDisposition.Unknown, legacy);
            Verify("000000000103", Table(null, tremble), miss, legacy);
        }
        var numeric = Prepare(Table(null, shield), menu);
        var marginal = JointSelectivityEstimator.EstimateQuery(SearchSelectivityInput.From(numeric.Model.CompiledSearch));
        check(marginal.Probability is > 0 and < 1, "Multiplayer-only cards must have a nonzero probability");

        // Old scans assumed offset zero when C chose an actual opening.
        // An explicit opening and searches without C keep their prior cursor.
        const string revision = ":DarvRewardOpening.v1";
        var affected = RequireBattle(tremble, "THUNDERCLAP", false);
        var plan = Prepare(affected, menu, solo);
        string current = SearchContinuationIdentity.For(plan);
        var history = new SearchContinuationSnapshot(plan.Model.CompiledSearch.SemanticFingerprint,
            plan.SnapshotFingerprint, 10, [], []) { ContinuationFingerprint = current[..^revision.Length] };
        check(current.EndsWith(revision, StringComparison.Ordinal) &&
            SearchContinuationIdentity.UsesPreviousScanRules(history, plan) &&
            !SearchContinuationIdentity.Matches(history, plan, current), "Recheck old unpinned solo reward + Darv scans");
        var oldBox = Prepare(RewardBox("BLOODLETTING", "POMMEL_STRIKE"), "0000000000HB", solo);
        check(SearchContinuationIdentity.For(oldBox).EndsWith(revision, StringComparison.Ordinal),
            "The same obsolete scan rule covers automatic quantities on reward-selected openings");
        foreach (var unaffected in new[] { Prepare(tremble, menu, solo), Prepare(Table(null, affected), menu),
            Prepare(affected with { OpeningRoute = new(leafy) }, menu, solo) })
            check(!SearchContinuationIdentity.For(unaffected).Contains(revision, StringComparison.Ordinal),
                "An unaffected search must retain its continuation identity");
    }

    private static void CheckCpu(PreparedSearch plan, string seed, Action<bool, string> check)
    {
        var families = FamilyExecutionCoordinator.CreateRegisteredFamilies(plan, false);
        check(families.Any(body => body.FamilyId == TransformationAggregateFamily.Id), "Missing Darv CPU filter");
        if (!VisibleSeedCandidateCodec.TryParseOrdinal(Beta111Profile.Instance, seed, out ulong ordinal, out _, out _))
            throw new InvalidOperationException(seed);
        var input = FamilyCandidateSet.Dense(new SearchBatch(ordinal, 1));
        var services = new FilterRuntimeServices(requiresGpu: false, failOnPhysicalRecovery: true);
        try
        {
            foreach (var family in families)
            {
                var handle = family.CreateExecution!(family, services);
                try
                {
                    var result = handle.FilterAsync(services, input, default).AsTask().GetAwaiter().GetResult();
                    check(result.Count == 1, family.FamilyId + " rejected the verified Darv seed " + seed);
                }
                finally { handle.DisposeAsync(services).AsTask().GetAwaiter().GetResult(); }
            }
        }
        finally { services.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }
}
