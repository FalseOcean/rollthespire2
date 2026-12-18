# Event Appearance: A Queue Is Not an Encounter Record

Predicting a seed's event queue for each Act is relatively inexpensive and useful. Asking whether the first question mark will contain a particular event requires a different calculation. The question mark must first become an event room, and the game skips queued events that are currently ineligible or already visited. The nth queue entry is therefore not the event actually encountered at the nth question mark.

The route matters too. Some routes have no question marks; others have only a few. An event in the queue is not an event you will encounter however you travel. Events affected by earlier actions also require knowledge of eligibility at entry, such as gold, health and deck, as well as visited-event history. Including all this in a fast seed search adds a different computational burden.

For particular event identities, I have therefore chosen to provide queue information in the seed finder. It reconstructs candidate order under the current configuration, accounts for the relevant opening event position, and removes known static exclusions. Eligibility that depends on future state still needs your judgment. I think this information is enough to help players find opportunities, while actual encounters need to be considered alongside the map and play history. Each Act has its own queue; a shared candidate pool across Acts does not give them one common queue.

## Filtering the question-mark room type first

Sometimes you do not need to guarantee a particular event; you simply want the opening question marks not to become combats or chests. The Events page can therefore require **the first one, first two, or first three question marks in Act 1 all to be event rooms**.

RT2 counts the question marks you enter in order, ignoring restrictions from neighbouring shops. Only an explicit opening pickup of {{relic:JUZU_BRACELET}} counts. In co-op, a pickup specified for any seat counts for the party. Later gains and losses are outside this check.

Room probabilities reset at the start of an Act, but the stream continues from the previous Act. What you find in Acts 2 and 3 depends on how many question marks you entered earlier. That’s why I kept this filter to Act 1. Once you have a seed, select the earlier routes on the [[map]] to check later rooms.

This answers which room type a question mark becomes first. You still need to consider whether the map has enough question marks, and whether your route and event eligibility allow the particular event you want.

See [[events|Events]] for filtering and [[map|Map]] for using the map in Seed Information.
