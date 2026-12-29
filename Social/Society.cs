using Nemora.Core;

namespace Nemora.Social;

public enum Outcome { Accepted, Duplicate, Invalid, Full, Unknown, Loop, TooEarly, NoContact,
    Denied, Distrusted, Unavailable, Expired, TooDistant }
public enum Account { Affirms, Disputes }
public readonly record struct Source(ulong Subject, long Sequence, ulong Origin);
public readonly record struct Route(Source Source, ulong Speaker, ulong Recipient);
public readonly record struct Meeting(ulong Speaker, ulong Recipient, long Time, bool InContact, bool FactionAccess);
public sealed record Testimony(Source Source, Account Account, ulong[] Path, long Learned, int Confidence)
{
    public bool Hearsay => Path.Length > 1;
}
public sealed record Recollection(Testimony Claim, Fact Evidence, long Age, int EmotionalWeight);

public sealed partial class Society
{
    public const int EdgeLimit = 16, ClaimLimit = 32, HopLimit = 8, QueueLimit = 4096;
    readonly Dictionary<ulong, Dictionary<Source, Testimony>> journals = new();
    readonly Dictionary<Route, long> pending = new();
    readonly Dictionary<(ulong Speaker,ulong Recipient),HashSet<Route>> contacts = new();
    bool Track(Route r,long due)
    {
        if(!pending.TryAdd(r,due)) return false;
        var pair=(r.Speaker,r.Recipient);
        if(!contacts.TryGetValue(pair,out var routes)) contacts.Add(pair,routes=[]);
        routes.Add(r);
        return true;
    }
    void Forget(Route r)
    {
        if(!pending.Remove(r)) return;
        var pair=(r.Speaker,r.Recipient);
        var routes=contacts[pair];
        routes.Remove(r);
        if(routes.Count==0) contacts.Remove(pair);
    }
    readonly CharacterHistories histories;
    public long Time { get; private set; }
    public int Limit { get; }
    public long Period { get; }
    public int Pending => pending.Count;

    public Society(int limit, long period)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(period);
        histories = new CharacterHistories(limit);
        Limit = limit;
        Period = period;
    }

    public void Advance(long time)
    {
        if (time < Time) throw new ArgumentOutOfRangeException(nameof(time));
        Time = time;
    }
    // Only forwarded accounts need a reverse index. The source already identifies direct owners.
    readonly Dictionary<Source,HashSet<ulong>> listeners=new();
    void Expire(Source key)
    {
        if(journals.TryGetValue(key.Origin,out var direct)) direct.Remove(key);
        if(listeners.Remove(key,out var people))
            foreach(var id in people) journals[id].Remove(key);
    }

    public Result Observe(Fact fact)
    {
        if(fact.Time!=Time) return Result.Invalid;
        var outcome=histories.Record(fact,out var evicted);
        if(evicted is {} old)
        {
            Expire(new(old.Subject,old.Sequence,old.Subject));
            if(old.Witness!=0) Expire(new(old.Subject,old.Sequence,old.Witness));
        }
        return outcome;
    }
    public Biography? Read(ulong id) => histories.Read(id);
    public IEnumerable<ulong> Ids => histories.Ids;

    // Removes a person and everything that names them, so nothing left behind points at a missing record.
    public bool Drop(ulong id)
    {
        if(!histories.Drop(id)) return false;
        foreach(var key in journals.Values.SelectMany(j=>j.Values)
            .Where(c=>c.Source.Subject==id || c.Source.Origin==id || c.Path.Contains(id)).Select(c=>c.Source).Distinct().ToArray())
            Expire(key);
        journals.Remove(id);
        foreach(var people in listeners.Values) people.Remove(id);
        foreach(var r in pending.Keys.Where(r=>r.Speaker==id || r.Recipient==id || r.Source.Subject==id || r.Source.Origin==id).ToArray())
            Forget(r);
        var gone=new Entity(id);
        links.Remove(gone);
        foreach(var edges in links.Values) edges.Remove(gone);
        foreach(var from in links.Where(l=>l.Value.Count==0).Select(l=>l.Key).ToArray()) links.Remove(from);
        return true;
    }
    public LifeState State(ulong id) => histories.State(id);
    // First-person memories only. Claims about other people go through Journal.
    public Memory[] Recall(ulong id) => histories.Recall(id,Time,Period,about:id);
    bool Available(ulong id) => id != 0 && State(id) is { Presence: Presence.Seen, Unconscious: not true };
    Memory? Evidence(Source key) => histories.RecallOne(key.Origin,key.Subject,key.Sequence,Time,Period);

    // No public constructor for a journal entry from a caller-supplied memory or path.
    public Outcome Remember(Source key, Account account)
    {
        if (!Enum.IsDefined(account)) return Outcome.Invalid;
        if (!Available(key.Origin)) return Outcome.Unavailable;
        if (Evidence(key) is not {} memory) return Outcome.Unknown;
        return Store(new(key, account, [key.Origin], Time, memory.Confidence));
    }

    Outcome Store(Testimony claim)
    {
        ulong owner = claim.Path[^1];
        if (!journals.TryGetValue(owner, out var journal))
        {
            if (journals.Count >= Limit) return Outcome.Full;
            journals.Add(owner, journal = new());
        }
        if (journal.ContainsKey(claim.Source)) return Outcome.Duplicate;
        if (journal.Count >= ClaimLimit)
        {
            foreach (var key in journal.Keys.Where(k=>Evidence(k)==null).ToArray()) Expire(key);
            if (journal.Count >= ClaimLimit) return Outcome.Full;
        }
        journal.Add(claim.Source, claim);
        if(claim.Hearsay)
        {
            if(!listeners.TryGetValue(claim.Source,out var people)) listeners.Add(claim.Source,people=[]);
            people.Add(owner);
        }
        return Outcome.Accepted;
    }

    public Recollection[] Journal(ulong viewer)
    {
        if (!journals.TryGetValue(viewer, out var journal)) return [];
        var result = new List<Recollection>();
        foreach (var claim in journal.Values)
            if (Evidence(claim.Source) is {} memory)
                result.Add(new(claim with { Path = [..claim.Path] }, memory.Evidence, memory.Age, memory.EmotionalWeight));
        return result.OrderByDescending(x=>x.Claim.Learned).ThenBy(x=>x.Claim.Source.Subject)
            .ThenBy(x=>x.Claim.Source.Sequence).ThenBy(x=>x.Claim.Source.Origin).ToArray();
    }

    bool Knows(ulong id, Source key) => journals.TryGetValue(id, out var journal) && journal.ContainsKey(key);

    public Outcome Schedule(Route route, long travel)
    {
        if (travel <= 0 || travel > long.MaxValue - Time || route.Recipient == 0) return Outcome.Invalid;
        if (!Available(route.Speaker) || State(route.Recipient).Sequence == 0 || State(route.Recipient).Presence == Presence.Dead) return Outcome.Unavailable;
        if (!Knows(route.Speaker, route.Source)) return Outcome.Unknown;
        var claim = journals[route.Speaker][route.Source];
        if (claim.Path.Contains(route.Recipient)) return Outcome.Loop;
        if (claim.Path.Length > HopLimit) return Outcome.TooDistant;
        if (Evidence(route.Source) == null) return Outcome.Expired;
        if (Knows(route.Recipient, route.Source) || pending.ContainsKey(route)) return Outcome.Duplicate;
        if (pending.Count >= QueueLimit)
        {
            Prune();
            if (pending.Count >= QueueLimit) return Outcome.Full;
        }
        Track(route, Time + travel);
        return Outcome.Accepted;
    }

    public void Prune()
    {
        foreach (var r in pending.Keys.ToArray())
            if (!Knows(r.Speaker,r.Source) || Knows(r.Recipient,r.Source) || Evidence(r.Source)==null ||
                State(r.Speaker).Presence==Presence.Dead || State(r.Recipient).Presence==Presence.Dead)
                Forget(r);
    }

    // Restore delivery work from the queue itself. Failed meetings never return subject data.
    public Outcome[] Contact(Meeting meeting, int budget = 64)
    {
        if (budget is < 1 or > 64) throw new ArgumentOutOfRangeException(nameof(budget));
        if (!meeting.InContact || !meeting.FactionAccess || meeting.Time != Time ||
            !Available(meeting.Speaker) || !Available(meeting.Recipient)) return [];
        if (!contacts.TryGetValue((meeting.Speaker,meeting.Recipient),out var routes)) return [];
        var due = routes.Where(r=>pending[r]<=Time)
            .OrderBy(r=>pending[r]).ThenBy(r=>r.Source.Subject).ThenBy(r=>r.Source.Sequence)
            .ThenBy(r=>r.Source.Origin).Take(budget).ToArray();
        return due.Select(r=>Deliver(r,meeting)).ToArray();
    }

    // A due route only permits an attempt. Contact must be attested at this simulation step.
    public Outcome Deliver(Route route, Meeting meeting)
    {
        if (!pending.TryGetValue(route, out var due)) return Outcome.Unknown;
        if (Time < due) return Outcome.TooEarly;
        if (meeting.Time != Time || !meeting.InContact || meeting.Speaker != route.Speaker ||
            meeting.Recipient != route.Recipient) return Outcome.NoContact;
        if (!meeting.FactionAccess) return Outcome.Denied;
        if (!Available(route.Speaker) || !Available(route.Recipient)) return Outcome.Unavailable;
        if (!Knows(route.Speaker, route.Source) || Evidence(route.Source)==null)
        {
            Forget(route);
            return Outcome.Expired;
        }
        int trust = RelationshipOf(new(route.Recipient),new(route.Speaker))?.Values.Trust ?? 0;
        if (trust <= 0) return Outcome.Distrusted;
        var prior = journals[route.Speaker][route.Source];
        int confidence = prior.Confidence * trust * 9 / 1000;
        if (confidence <= 0) return Outcome.Distrusted;
        var result = Store(prior with { Learned = Time, Path = [..prior.Path, route.Recipient], Confidence = confidence });
        if (result != Outcome.Full) Forget(route);
        return result;
    }
}
