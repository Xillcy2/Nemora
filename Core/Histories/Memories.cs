namespace Nemora.Core;

public enum Perspective { Personal, Witness }
public readonly record struct Memory(ulong Owner, Perspective Perspective, Fact Evidence,
    long Age, int Strength, int Confidence, int EmotionalWeight);

public sealed partial class CharacterHistories
{
    public LifeState State(ulong subject) => entries.TryGetValue(subject, out var e) ? e.Current : default;

    // Caller supplies a monotonic simulation time, independent of the engine's resettable tick.
    // Project on demand so expiry never mutates a save or requires a population sweep.
    public Memory[] Recall(ulong owner, long now, long decayPeriod, LifeEvent? kind = null,
        ulong? about = null, int limit = History.Capacity)
    {
        ArgumentOutOfRangeException.ThrowIfZero(owner);
        ArgumentOutOfRangeException.ThrowIfNegative(now);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(decayPeriod);
        if (limit is < 1 or > History.Capacity) throw new ArgumentOutOfRangeException(nameof(limit));
        IEnumerable<Memory> Eligible()
        {
            IEnumerable<Entry> candidates = about is ulong id
                ? entries.TryGetValue(id, out var one) ? [one] : []
                : entries.Values;
            foreach (var entry in candidates)
            foreach (var f in entry.Recent)
            {
                if ((!kind.HasValue || f.Kind == kind) && Project(f,owner,now,decayPeriod) is {} memory)
                    yield return memory;
            }
        }
        return Eligible().OrderByDescending(m => m.Strength).ThenBy(m => m.Age)
            .ThenBy(m => m.Evidence.Subject).ThenByDescending(m => m.Evidence.Sequence)
            .Take(limit).ToArray();
    }

    public bool HasFutureObservations(long now) => entries.Values.Any(e=>e.Current.Time > now);

    public Memory? RecallOne(ulong owner, ulong subject, long sequence, long now, long decayPeriod)
    {
        ArgumentOutOfRangeException.ThrowIfZero(owner);
        ArgumentOutOfRangeException.ThrowIfNegative(now);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(decayPeriod);
        if (entries.TryGetValue(subject, out var entry))
            foreach (var f in entry.Recent)
                if (f.Sequence == sequence) return Project(f,owner,now,decayPeriod);
        return null;
    }

    static Memory? Project(Fact f, ulong owner, long now, long decayPeriod)
    {
        if (f.Time > now) return null;
        bool personal = f.Subject == owner;
        if (personal ? f.Kind is LifeEvent.Death or LifeEvent.Missing : f.Witness != owner) return null;
        int weight = f.Kind switch {
            LifeEvent.Death => 10,
            LifeEvent.Injury when f.Injury!.Value.After == Limb.Stump &&
                f.Injury.Value.Before != Limb.Replaced => 9,
            LifeEvent.Injury => 7,
            LifeEvent.Knockout or LifeEvent.Held or LifeEvent.Rescued => 6,
            LifeEvent.Released or LifeEvent.Awoke => 4,
            LifeEvent.Faction or LifeEvent.Squad => 3,
            _ => 1
        };
        long age = now - f.Time;
        long faded = age / decayPeriod;
        if (faded >= weight) return null;
        return new(owner, personal ? Perspective.Personal : Perspective.Witness,
            f with { Witness = 0 }, age, weight - (int)faded, personal ? 100 : 90, weight);
    }
}
