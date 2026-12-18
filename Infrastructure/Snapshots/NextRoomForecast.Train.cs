using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using RolltheSpire2.Compatibility.ModPrediction.Things;
using RolltheSpire2.Core.Identity;

namespace RolltheSpire2.Infrastructure.Snapshots;

internal sealed partial class NextRoomForecast
{
    // One conditional line on hover. Never invoke PullNextEvent: even a
    // successful read marks an event visited and changes the corridor cursor.
    internal ModelKey? TrainNext(RoomType room)
    {
        if (IsBlitz || run.CurrentActIndex != 2 ||
            ThingsWorldObservation.ReadTrain(run.Act.GetType()) is not { } train) return null;
        if (room == RoomType.Event)
        {
            bool Allowed(ModelKey key)
            {
                var id = new ModelId(key.Category, key.Entry);
                if (run.VisitedEventIds.Contains(id)) return false;
                if (key.Entry == "THINGS_REGISTERED_MAIL") return ThingsUpcoming.MailHere(run);
                return ThingsUpcoming.Eligible(ModelDb.GetById<EventModel>(id), run, 0) == true;
            }
            return train.EventOrder(run.Rng.Seed, Allowed).Select(k => (ModelKey?)k).FirstOrDefault();
        }
        bool elite = room == RoomType.Elite;
        var pool = (IEnumerable<EncounterModel>)run.Act.GetType().GetProperty(
            elite ? "AllTrainEliteEncounters" : "AllTrainRegularEncounters")!.GetValue(null)!;
        var ids = pool.Select(m => m.Id).ToHashSet();
        int prior = 0;
        bool checkedElite = false;
        if (run.MapPointHistory.Count > 2)
        foreach (var entry in run.MapPointHistory[2].Reverse())
        {
            if (entry.Rooms.Any(r => r.RoomType == room && r.ModelId != null && ids.Contains(r.ModelId))) prior++;
            if (!elite || checkedElite) continue;
            if (entry.Rooms.Any(r => r.RoomType == RoomType.Elite)) checkedElite = true;
            else if (entry.PlayerStats.SelectMany(s => s.EventChoices).Any(choice => choice.Title?.LocEntryKey is
                "THINGS_ABRUPT_DECK.pages.INITIAL.options.PICK_UNCOMMON.title" or
                "THINGS_ECLIPSED_SUNDIAL.pages.INITIAL.options.FACE_ECLIPSE.title")) return null;
        }
        return train.Encounters(run.Rng.Seed, elite).Skip(prior).Select(k => (ModelKey?)k).FirstOrDefault();
    }
}
