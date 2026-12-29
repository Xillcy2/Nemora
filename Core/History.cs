namespace Nemora.Core;

public enum Limb : byte { Original, Stump, Replaced, Crushed }
public readonly record struct Change(long Tick, int Part, string Name, Limb Before, Limb After);
public enum Result { Accepted, Duplicate, Unrelated, Invalid, Gap }

public sealed class History
{
    public const int Capacity = 32;
    // Most tracked identities have no medical transitions. Grow only on first use.
    readonly List<Change> events = new();
    public IReadOnlyList<Change> Events { get; }
    public ulong Subject { get; private set; }
    public long Total { get; private set; }
    public bool Incomplete { get; private set; }

    public bool Detached { get; private set; }
    public void Detach()
    {
        if (Subject == 0) throw new InvalidDataException();
        Detached = true;
    }

    public History() => Events = events.AsReadOnly();

    public bool Bind(ulong id)
    {
        if (id == 0 || Subject != 0) return false;
        Subject = id;
        return true;
    }

    public Result Record(ulong id, Change e)
    {
        if (Detached || Subject == 0 || Subject != id) return Result.Unrelated;
        if (e.Tick < 0 || e.Part < 0 || e.Name is null || e.Name.Length > 128 ||
            !Enum.IsDefined(e.Before) || !Enum.IsDefined(e.After) || e.Before == e.After ||
            Total == long.MaxValue)
        {
            Incomplete = true;
            return Result.Invalid;
        }
        bool gap = false;
        for (int i = events.Count - 1; i >= 0; i--)
        {
            var last = events[i];
            if (last.Part != e.Part) continue;
            if (last == e) return Result.Duplicate;
            gap = last.Name != e.Name || last.After != e.Before;
            break;
        }
        if (events.Count == Capacity) events.RemoveAt(0);
        events.Add(e);
        Total++;
        Incomplete |= gap;
        return gap ? Result.Gap : Result.Accepted;
    }

    internal void RestoreCounters(long total, bool incomplete)
    {
        if (total < Total || total == long.MaxValue || (total > Total && Total != Capacity)
            || (Incomplete && !incomplete)) throw new InvalidDataException();
        Total = total;
        Incomplete = incomplete;
    }
}
