using System.Reflection;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Unlocks;
using RolltheSpire2.Compatibility;
using RolltheSpire2.Core.Authority;
using RolltheSpire2.Core.Identity;
using RolltheSpire2.Core.Prediction;
using RolltheSpire2.Core.World.Snapshots;
using RolltheSpire2.Infrastructure.Snapshots;
using RolltheSpire2.Search.Contracts;
using RolltheSpire2.Search.Runtime;
using RolltheSpire2.Search.Semantics;

internal static class CustomOpeningCardChecks
{
    internal static void Run(string output)
    {
        var receipts = new List<object>();
        const string seed = "4CP88N3L2EHD";
        const int ascension = 0;
        var input = TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance, seed);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var stateProperty = typeof(RunManager).GetProperty("State", flags)!;
        var ascensionProperty = typeof(RunManager).GetProperty("AscensionManager", flags)!;
        var oldState = stateProperty.GetValue(RunManager.Instance);
        var oldAscension = ascensionProperty.GetValue(RunManager.Instance);
        var sets = new (string[] Sources, bool Party)[] { (["SPECIALIZED","ALL_STAR"], false),
            (["SPECIALIZED","INSANITY","ALL_STAR"], false), (["SEALED_DECK","SPECIALIZED","ALL_STAR"], false),
            (["DRAFT","SPECIALIZED","ALL_STAR"], true), (["SPECIALIZED"], false) };
        var quantityReceipts = new List<object>();
        var cases = sets.Select(s => (s.Sources, s.Party, Hoarder: true)).Concat(
            sets.Where(s => s.Sources.Any(id => id is "DRAFT" or "SEALED_DECK" or "INSANITY"))
                .Select(s => (s.Sources, s.Party, Hoarder: false)));
        try
        {
            foreach (var (sources, party, hoarder) in cases)
            {
                bool vintage = sources.Length == 1;
                var config = new CustomRunSearchConfig("Standard", sources.Select(id => new CustomRunModifier(id))
                    .Append(new("CHARACTER_CARDS", "DEFECT"))
                    .Concat(hoarder ? new CustomRunModifier[] { new("HOARDER") } : [])
                    .Concat(vintage ? new CustomRunModifier[] { new("VINTAGE") } : []).ToArray());
                ModifierModel Modifier(CustomRunModifier m)
                {
                    var mod = ModelDb.GetById<ModifierModel>(new ModelId("MODIFIER", m.Id)).ToMutable();
                    if (mod is CharacterCards extra) extra.CharacterModel = ModelDb.Character<Defect>().Id;
                    return mod;
                }
                Player[] players = party ? [Player.CreateForNewRun<Ironclad>(UnlockState.all, 1), Player.CreateForNewRun<Silent>(UnlockState.all, 2)] :
                    [Player.CreateForNewRun<Ironclad>(UnlockState.all, 1)];
                // 0.114 added isCustomGame to this test factory. The older formal host
                // can still build against its frozen game references.
                var run = CreateCustomRun(players, config.Modifiers.Select(Modifier).ToArray(), seed, ascension);
                stateProperty.SetValue(RunManager.Instance,run);
                ascensionProperty.SetValue(RunManager.Instance,NativeGameFixture.StandardAscension(ascension));
                run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<MegaCrit.Sts2.Core.Models.RelicPools.SharedRelicPool>().GetUnlockedRelics(run.UnlockState), run.Rng.UpFront);
                foreach (var member in players) member.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
                var roster = players.Select(p => new ModelKey("CHARACTER", p.Character.Id.Entry)).ToArray();
                for (int slot = 0; slot < players.Length; slot++)
                {
                    var player = players[slot];
                    var authority = RuntimeContextAuthorityCapture.CaptureRuntimeReadOnly(Beta111Profile.Instance, seed,
                        CharacterIdentity.FromKey(roster[slot]), ascension, NativeGameFixture.GameVersionOr("0.114.0"), players.Length, slot,
                        party ? WorldGameMode.Multiplayer : WorldGameMode.Singleplayer, PredictionGameModeAuthority.ExplicitRequest,
                        UnlockState.all, roster);
                    var groups = new List<(string Source, CardModel[] Cards)>();
                    foreach (var source in sources)
                    {
                        var pool = source == "ALL_STAR" ? ModelDb.CardPool<ColorlessCardPool>() : player.Character.CardPool;
                        bool grid = source is "DRAFT" or "SEALED_DECK";
                        var options = grid ? new CardCreationOptions([pool], CardCreationSource.Other, CardRarityOddsType.RegularEncounter)
                            .WithFlags(CardCreationFlags.NoUpgradeRoll | CardCreationFlags.IsCardReward) :
                            CardCreationOptions.ForNonCombatWithUniformOdds([pool]).WithFlags(CardCreationFlags.NoRarityModification);
                        if (source == "ALL_STAR") options.WithFlags(CardCreationFlags.NoCardPoolModifications);
                        if (source == "SEALED_DECK") options.WithFlags(CardCreationFlags.ForceRarityOddsChange);
                        int groupCount = source switch { "DRAFT" => 10, "INSANITY" => 30, "ALL_STAR" => 5, _ => 1 };
                        int groupSize = source switch { "DRAFT" => 3, "SEALED_DECK" => 30, _ => 1 };
                        for (int i = 0; i < groupCount; i++)
                            groups.Add((source, CardFactory.CreateForReward(player, groupSize, options).Select(c => c.Card).ToArray()));
                    }
                    var preview = CustomOpeningSearch.Preview(authority, config, input, true);
                    if (preview.Issue != null || preview.Groups.Count != groups.Count || groups.Where((g,i) =>
                        preview.Groups[i].Source != g.Source ||
                        !preview.Groups[i].Cards.Select(c => c.Key).SequenceEqual(g.Cards.Select(Key)) ||
                        preview.Groups[i].Picks != (g.Source == "DRAFT" ? 1 : g.Source == "SEALED_DECK" ? 10 : 0) ||
                        preview.Groups[i].Copies != (g.Source == "SPECIALIZED" ? 5 : 1) * (hoarder ? 3 : 1)).Any())
                        throw new InvalidOperationException($"Prediction differs from native offers: {string.Join("+",sources)} P{slot+1}: {preview.Issue}");
                    if (CustomOpeningSearch.Preview(authority, config, input, false) is not { Groups.Count: 0, Issue: "CustomRun.NoOpeningAward" })
                        throw new InvalidOperationException("Tutorial without Neow displayed opening cards");
                    if (!hoarder)
                    {
                        quantityReceipts.Add(CheckQuantities(authority, config, input, groups));
                        continue;
                    }
                    static ModelKey Key(CardModel c) => new(c.Id.Category, c.Id.Entry);
                    var picked = groups.SelectMany(g => g.Cards.Take(g.Source=="SEALED_DECK" ? 10 : 1)
                        .SelectMany(c => Enumerable.Repeat(c,g.Source=="SPECIALIZED" ? 15 : 3))).ToArray();
                    static CustomOpeningCardMinimum[] Counts(IEnumerable<CardModel> cs) =>
                        cs.GroupBy(Key).Select(g => new CustomOpeningCardMinimum(g.Key, g.Count())).ToArray();
                    var query = SearchQuery.Empty with { CustomOpeningCardGoals = [new(null, false, Counts(picked),
                        picked.Count(c => c.Rarity == CardRarity.Rare))] };
                    var result = CustomOpeningSearch.ForSeat(authority,query,config,input,true,default);
                    if (result.Disposition != SearchDisposition.Match) throw new InvalidOperationException(
                        $"{string.Join("+",sources)} P{slot+1}: {result.Disposition} {result.FailureCode}; " +
                        $"own={authority.EffectAuthority?.CharacterRewardPoolExact}/{authority.EffectAuthority?.CharacterRewardHooksNoOpExact}; " +
                        $"other={authority.EffectAuthority?.OtherCharacterPoolsExact}/{authority.EffectAuthority?.OtherCharacterRewardHooksNoOpExact}");
                    var effects = authority.EffectAuthority!;
                    var identityOnly = authority.WithEffectAuthority(effects with { CharacterRewardPoolExact = false,
                        ColorlessRewardPoolExact = false, OtherCharacterPoolsExact = false });
                    if (CustomOpeningSearch.ForSeat(identityOnly,query,config,input,true,default).Disposition != SearchDisposition.Match)
                        throw new InvalidOperationException("Missing card behavior metadata suppressed copied identities");
                    var missingCardFacts = authority.WithEffectAuthority(effects with { CharacterRewardPoolExact = false,
                        CharacterRewardIdentityPoolExact = false });
                    if (CustomOpeningSearch.ForSeat(missingCardFacts,query,config,input,true,default).Disposition != SearchDisposition.Unknown ||
                        CustomOpeningSearch.ForSeat(authority,query,config,input,false,default).Disposition != SearchDisposition.NoMatch)
                        throw new InvalidOperationException("Unavailable card authority or absent opening");
                    var product = result.Evidence.Where(e => e.Code == "CustomRun.OpeningGroup").ToArray();
                    if (groups.Count != product.Length || groups.Where((g,i) =>
                        g.Source != product[i].OutcomeId || !g.Cards.Select(Key).SequenceEqual(product[i].OrderedOptionKeys!)).Any())
                        throw new InvalidOperationException("Native ordered groups differ: " + string.Join("+",sources) + " P" + slot);
                    var bad = query with { CustomOpeningCardGoals = [new("SPECIALIZED", false,
                        [new(Key(groups.First(g => g.Source == "SPECIALIZED").Cards[0]),16)])] };
                    if (CustomOpeningSearch.ForSeat(authority,bad,config,input,true,default).Disposition != SearchDisposition.NoMatch)
                        throw new InvalidOperationException("Specialized/Hoarder copy limit");
                    if (sources.Any(s => s is "DRAFT" or "SEALED_DECK"))
                    {
                        string source = sources.First(s => s is "DRAFT" or "SEALED_DECK");
                        var flat = groups.Where(g => g.Source == source).SelectMany(g => g.Cards).ToArray();
                        var candidates = query with { CustomOpeningCardGoals = [new(source,true,Counts(flat))] };
                        if (CustomOpeningSearch.ForSeat(authority,candidates,config,input,true,default).Disposition != SearchDisposition.Match)
                            throw new InvalidOperationException("Flat native offers lost");
                        if (source == "DRAFT")
                        {
                            var exclusive = groups.Where(g => g.Source == "DRAFT").Select(g => g.Cards.Where(c =>
                                flat.Count(x => Key(x) == Key(c)) == 1).Take(2).ToArray()).First(pair => pair.Length == 2);
                            var clash = query with { CustomOpeningCardGoals = exclusive.Select(c =>
                                new CustomOpeningCardGoal("DRAFT",false,[new(Key(c),1)])).ToArray() };
                            foreach (var row in clash.CustomOpeningCardGoals)
                                if (CustomOpeningSearch.ForSeat(authority,clash with { CustomOpeningCardGoals=[row] },config,input,true,default)
                                    .Disposition != SearchDisposition.Match) throw new InvalidOperationException("Isolated draft goal");
                            if (CustomOpeningSearch.ForSeat(authority,clash,config,input,true,default).Disposition != SearchDisposition.NoMatch)
                                throw new InvalidOperationException("Two exclusive targets from the same round accepted");
                        }
                        var impossible = candidates with { CustomOpeningCardGoals = [new(source,false,
                            Counts(flat).Select(c => c with { Minimum = c.Minimum * 3 }).ToArray())] };
                        if (CustomOpeningSearch.ForSeat(authority,impossible,config,input,true,default).Disposition != SearchDisposition.NoMatch)
                            throw new InvalidOperationException("Disjoint selections accepted");
                    }
                    // Keep the native rewards stream and rarity odds left by these actual opening draws.
                    var room = new CombatRoom(ModelDb.AllEncounters.First(e => e.RoomType == RoomType.Monster).ToMutable(), run);
                    var rewards = new RewardsSet(player).WithRewardsFromRoom(room);
                    rewards.GenerateWithoutOffering().GetAwaiter().GetResult();
                    var nextCards = rewards.Rewards.OfType<CardReward>().SelectMany(r => r.Cards).Select(Key).ToArray();
                    var nextRelic = rewards.Rewards.OfType<RelicReward>().SingleOrDefault()?.Relic;
                    if (vintage != (nextRelic != null && nextCards.Length == 0)) throw new InvalidOperationException("Vintage room shape");
                    var nextPotion = rewards.Rewards.OfType<PotionReward>().SingleOrDefault()?.Potion;
                    var withCombat = query with {
                        CombatCardRewards = vintage ? null : new(1, CombatRewardSequenceOrderMode.Ordered, [nextCards[0]]),
                        CombatRelicRewards = nextRelic == null ? null : new(1, CombatRewardSequenceOrderMode.Ordered, [new ModelKey("RELIC",nextRelic.Id.Entry)]),
                        CombatPotionRewards = new(1, CombatRewardSequenceOrderMode.Ordered,
                            [nextPotion == null ? new(CombatPotionSlotRequirement.NoDrop,null) :
                                new(CombatPotionSlotRequirement.DropSpecific,new ModelKey(nextPotion.Id.Category,nextPotion.Id.Entry))]) };
                    var battle = CustomOpeningSearch.ForSeat(authority,withCombat,config,input,true,default);
                    if (battle.Disposition != SearchDisposition.Match) throw new InvalidOperationException(
                        $"Native first room mismatch: P{slot+1} {string.Join("+",sources)}: {battle.Disposition} {battle.FailureCode}; " +
                        $"cards={string.Join(",",nextCards.Select(k=>k.Entry))} pot={nextPotion?.Id}");
                    receipts.Add(new { seed, slot, sources, character=roster[slot].Entry, nextCards=nextCards.Select(k=>k.Entry), potion=nextPotion?.Id.Entry, relic=nextRelic?.Id.Entry,
                        cards=groups.Select(g=>new { g.Source, keys=g.Cards.Select(c=>c.Id.Entry).ToArray() }).ToArray() });
                }
            }
            CheckPartyPotions(output);
            CheckTutorialGuest(output);
        }
        finally
        {
            stateProperty.SetValue(RunManager.Instance,oldState);
            ascensionProperty.SetValue(RunManager.Instance,oldAscension);
        }
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output,"opening-card-quantities.json"), JsonSerializer.Serialize(quantityReceipts));
        File.WriteAllText(Path.Combine(output,"vanilla-opening-cards.json"),JsonSerializer.Serialize(receipts));
        Console.WriteLine($"CUSTOM_OPENING_PASS nativeSeats={receipts.Count} exactGroups=true sameSelection=true");
    }

    private static object CheckQuantities(RuntimeContextAuthoritySnapshot authority, CustomRunSearchConfig config,
        TrustedRootHashInput input, List<(string Source, CardModel[] Cards)> groups)
    {
        static ModelKey Key(CardModel card) => new(card.Id.Category, card.Id.Entry);
        static CustomOpeningCardMinimum[] Counts(IEnumerable<ModelKey> cards) =>
            cards.GroupBy(key => key).Select(g => new CustomOpeningCardMinimum(g.Key, g.Count())).ToArray();

        string source = groups.First(g => g.Source is "DRAFT" or "SEALED_DECK" or "INSANITY").Source;
        var offers = groups.Where(g => g.Source == source).Select(g => g.Cards.Select(Key).ToArray()).ToArray();
        var all = offers.SelectMany(cards => cards).ToArray();
        var repeated = all.GroupBy(key => key).OrderByDescending(g => g.Count()).First().Key;
        ModelKey[] picked = source switch
        {
            "DRAFT" => offers.Select(round => round.Contains(repeated) ? repeated : round[0]).ToArray(),
            "SEALED_DECK" => all.Take(10).ToArray(),
            _ => all
        };
        int limit = source == "INSANITY" ? 30 : 10;
        if (all.Length != 30 || picked.Length != limit || picked.Distinct().Count() < 2 ||
            source != "SEALED_DECK" && picked.Count(k => k == repeated) < 2)
            throw new InvalidOperationException("Native fixture needs multiple targets, including reachable repeats");

        SearchQueryEvaluation Check(SearchDisposition expected, params CustomOpeningCardGoal[] goals)
        {
            var query = SearchQuery.Empty with { CustomOpeningCardGoals = goals };
            var result = CustomOpeningSearch.ForSeat(authority, query, config, input, true, default);
            if (result.Disposition != expected)
                throw new InvalidOperationException($"{source} P{authority.PlayerSlotIndex + 1}: wanted {expected}, got {result.Disposition}");
            return result;
        }

        var target = new CustomOpeningCardGoal(source, false, Counts(picked));
        var extra = source == "SEALED_DECK" ? all[10] : repeated;
        Check(SearchDisposition.Match, target);
        Check(SearchDisposition.NoMatch, target with { Cards = Counts(picked.Append(extra)) });
        if (source is "DRAFT" or "SEALED_DECK")
            Check(SearchDisposition.Match, target with { CandidatesOnly = true, Cards = Counts(all) });
        // Even under the overall limit, each named card must be obtainable often enough.
        int available = source == "DRAFT" ? offers.Count(row => row.Contains(repeated)) : all.Count(k => k == repeated);
        Check(SearchDisposition.NoMatch, target with { Cards = [new(repeated, available + 1)] });

        var specialized = groups.Single(g => g.Source == "SPECIALIZED").Cards.SelectMany(c => Enumerable.Repeat(Key(c), 5));
        var stars = groups.Where(g => g.Source == "ALL_STAR").SelectMany(g => g.Cards).Select(Key);
        var combined = picked.Concat(specialized).Concat(stars).ToArray();
        var result = Check(SearchDisposition.Match, target, new("SPECIALIZED", false, Counts(specialized)),
            new("ALL_STAR", false, Counts(stars)), new(null, false, Counts(combined)));
        var witness = result.Evidence.Single(e => e.Code == "CustomRun.OpeningCards").AcquisitionOrder!;
        if (combined.Length != limit + 10 || !Counts(witness).OrderBy(c => c.Card.Serialized)
                .SequenceEqual(Counts(combined).OrderBy(c => c.Card.Serialized)))
            throw new InvalidOperationException("Opening sources or witness multiplicities differ");
        Check(SearchDisposition.NoMatch, target with { Cards = Counts(combined) });
        return new { source, seat = authority.PlayerSlotIndex + 1, candidates = all.Length, limit,
            targets = target.Cards, extra, available, witness };
    }

    private static RunState CreateCustomRun(Player[] players, ModifierModel[] modifiers, string seed, int ascension)
    {
        var factory = typeof(RunState).GetMethod(nameof(RunState.CreateForTest))!;
        bool separateCustomFlag = factory.GetParameters().Any(p => p.Name == "isCustomGame");
        var mode = separateCustomFlag ? GameMode.Standard : Enum.Parse<GameMode>("Custom");
        return (RunState)factory.Invoke(null, factory.GetParameters().Select(p => p.Name switch
        {
            "players" => (object)players, "modifiers" => modifiers, "gameMode" => mode, "isCustomGame" => true,
            "ascensionLevel" => ascension, "seed" => seed, _ => p.DefaultValue
        }).ToArray())!;
    }

    private static void CheckPartyPotions(string output)
    {
        // Find a true double drop using the native seat-owned starting stream.
        string seed = Enumerable.Range(1,1000).Select(n => n.ToString("D12")).First(s =>
        {
            ulong root = MegaCrit.Sts2.Core.Helpers.StringHelper.GetDeterministicHashCode(s);
            return Enumerable.Range(0,2).All(i => new MegaCrit.Sts2.Core.Random.Rng(root + (ulong)i, "rewards").NextFloat() < .4f);
        });
        ModelKey[] roster = [new("CHARACTER","IRONCLAD"),new("CHARACTER","SILENT")];
        var authority = CaptureParty(seed,roster,[UnlockState.all,UnlockState.all]);
        var config = new CustomRunSearchConfig("Standard",[new("VINTAGE")]);
        var input = TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance,seed);
        var results = new List<object>();
        var expected = new (string Potion,string Relic)[2];
        foreach (int[] order in new int[][] { [0,1], [1,0] })
        {
            Player[] players = [Player.CreateForNewRun<Ironclad>(UnlockState.all,1),Player.CreateForNewRun<Silent>(UnlockState.all,2)];
            var run = CreateCustomRun(players,[ModelDb.Modifier<Vintage>().ToMutable()],seed,0);
            typeof(RunManager).GetProperty("State",BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(RunManager.Instance,run);
            run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<MegaCrit.Sts2.Core.Models.RelicPools.SharedRelicPool>().GetUnlockedRelics(run.UnlockState),run.Rng.UpFront);
            foreach (var player in players) player.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
            var room = new CombatRoom(ModelDb.AllEncounters.First(e => e.RoomType == RoomType.Monster).ToMutable(),run);
            foreach (int slot in order)
            {
                int[] Counters() => [run.Rng.CombatPotionGeneration.ToSerializable().counter,
                    players[0].PlayerRng.Rewards.ToSerializable().counter, players[1].PlayerRng.Rewards.ToSerializable().counter];
                var before = Counters();
                var set = new RewardsSet(players[slot]).WithRewardsFromRoom(room);
                set.GenerateWithoutOffering().GetAwaiter().GetResult();
                string potion = set.Rewards.OfType<PotionReward>().Single().Potion!.Id.Entry;
                string relic = set.Rewards.OfType<RelicReward>().Single().Relic!.Id.Entry;
                var after = Counters();
                if (before[0] != after[0] || before[2-slot] != after[2-slot] || before[1+slot] >= after[1+slot])
                    throw new InvalidOperationException("Vintage reward affected the wrong RNG");
                if (order[0] == 0) expected[slot] = (potion,relic);
                else if (expected[slot] != (potion,relic)) throw new InvalidOperationException("Reward order changed the native panel");
                var query = SearchQuery.Empty with {
                    CombatPotionRewards = new(1,CombatRewardSequenceOrderMode.Ordered,[new(CombatPotionSlotRequirement.DropSpecific,new("POTION",potion))]),
                    CombatRelicRewards = new(1,CombatRewardSequenceOrderMode.Ordered,[new ModelKey("RELIC",relic)]) };
                var check = CustomOpeningSearch.ForSeat(authority.Players[slot],query,config,input,true,default);
                if (check.Disposition != SearchDisposition.Match) throw new InvalidOperationException("Dual-drop P" + slot + " " + check);
                results.Add(new {seed,order,slot,potion,relic,before,after,exact=check.Disposition.ToString()});
            }
        }
        if (expected[0].Potion == expected[1].Potion) throw new InvalidOperationException("Choose a distinguishing double-drop seed");
        var swapped = SearchQuery.Empty with { CombatPotionRewards = new(1,CombatRewardSequenceOrderMode.Ordered,
            [new(CombatPotionSlotRequirement.DropSpecific,new("POTION",expected[1].Potion))]) };
        if (CustomOpeningSearch.ForSeat(authority.Players[0],swapped,config,input,true,default).Disposition != SearchDisposition.NoMatch)
            throw new InvalidOperationException("P1 accepted P2 potion");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output,"vintage-party-potion.json"),JsonSerializer.Serialize(results));
        Console.WriteLine($"VINTAGE_PARTY_PASS seed={seed} orders=2 drops={expected[0].Potion}/{expected[1].Potion}");
    }

    private static OrderedPartyAuthority CaptureParty(string seed, ModelKey[] roster, UnlockState[] unlocks)
    {
        bool wasTesting = MegaCrit.Sts2.Core.TestSupport.TestMode.IsOn;
        try
        {
            MegaCrit.Sts2.Core.TestSupport.TestMode.IsOn = false;
            return PartyRuntimeAuthorityCapture.Capture(Beta111Profile.Instance,seed,roster,
                unlocks.Select(u=>u.ToSerializable()).ToArray(),0,NativeGameFixture.GameVersionOr("0.114.0"));
        }
        finally { MegaCrit.Sts2.Core.TestSupport.TestMode.IsOn = wasTesting; }
    }

    private static void CheckTutorialGuest(string output)
    {
        const string seed = "000000000009";
        var fresh = new UnlockState([],[],0);
        ModelKey[] roster = [new("CHARACTER","SILENT"), new("CHARACTER","IRONCLAD")];
        var party = CaptureParty(seed,roster,[UnlockState.all,fresh]);
        var input = TrustedRootHashInput.FromCanonicalSeed(Beta111Profile.Instance,seed);
        var checks = new List<object>();
        foreach (bool vintage in new[] { false,true })
        {
            string id = vintage ? "VINTAGE" : "FLIGHT";
            var config = new CustomRunSearchConfig("Standard",[new(id)]);
            var guest = Player.CreateForNewRun<Ironclad>(fresh,2);
            Player[] players = [Player.CreateForNewRun<Silent>(UnlockState.all,1),guest];
            var run = CreateCustomRun(players,[ModelDb.GetById<ModifierModel>(new ModelId("MODIFIER",id)).ToMutable()],seed,0);
            typeof(RunManager).GetProperty("State",BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(RunManager.Instance,run);
            run.SharedRelicGrabBag.Populate(ModelDb.RelicPool<MegaCrit.Sts2.Core.Models.RelicPools.SharedRelicPool>().GetUnlockedRelics(run.UnlockState),run.Rng.UpFront);
            foreach (var p in players) p.PopulateRelicGrabBagIfNecessary(run.Rng.UpFront);
            var expected = new List<ModelKey[]>();
            var goals = new List<CombatPotionRewardSlotSearchCondition>();
            for (int battle = 1; battle <= 8; battle++)
            {
                var encounter = ModelDb.AllEncounters.First(e => e.RoomType == RoomType.Monster).ToMutable();
                run.AppendToMapPointHistory(MegaCrit.Sts2.Core.Map.MapPointType.Monster,RoomType.Monster,encounter.Id);
                var room = new CombatRoom(encounter,run);
                var set = new RewardsSet(guest).WithRewardsFromRoom(room);
                set.GenerateWithoutOffering().GetAwaiter().GetResult();
                var potion = set.Rewards.OfType<PotionReward>().SingleOrDefault()?.Potion;
                var cards = set.Rewards.OfType<CardReward>().SelectMany(r=>r.Cards).Select(c=>new ModelKey("CARD",c.Id.Entry));
                var potions = potion == null ? Array.Empty<ModelKey>() : [new("POTION",potion.Id.Entry)];
                var relics = set.Rewards.OfType<RelicReward>().Select(r=>new ModelKey("RELIC",r.Relic!.Id.Entry));
                expected.Add(cards.Concat(potions).Concat(relics).ToArray());
                goals.Add(potion == null ? new(CombatPotionSlotRequirement.NoDrop,null) :
                    new(CombatPotionSlotRequirement.DropSpecific,new("POTION",potion.Id.Entry)));
            }
            var query = SearchQuery.Empty with { CombatPotionRewards = new(goals.Count,CombatRewardSequenceOrderMode.Ordered,goals) };
            var eval = CustomOpeningSearch.ForSeat(party.Players[1],query,config,input,true,default);
            var actual = eval.Evidence.Where(e=>e.Code=="CustomRun.CombatReward").ToArray();
            if (actual.Length != expected.Count || expected.Where((panel,i)=>!panel.SequenceEqual(actual[i].OrderedOptionKeys!)).Any())
                throw new InvalidOperationException($"Tutorial guest {id}: {eval.FailureCode}; expected={JsonSerializer.Serialize(expected.Select(row=>row.Select(k=>k.Entry)))} actual={JsonSerializer.Serialize(actual.Select(row=>row.OrderedOptionKeys?.Select(k=>k.Entry)))}");
            checks.Add(new {seed, guest=1, modifier=id, panels=expected.Select(row=>row.Select(k=>k.Serialized).ToArray()).ToArray()});
        }
        File.WriteAllText(Path.Combine(output,"tutorial-guest.json"),JsonSerializer.Serialize(checks));
        Console.WriteLine("CUSTOM_TUTORIAL_PASS freshGuest=true nativePanels=16 fixed=1..7 regular=8 vintage=true");
    }
}
