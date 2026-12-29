using System.Text.Json;
using Nemora.Core;
using Nemora.Social;

namespace Nemora.Scale;

public enum Admission { Buffered, Backpressure, Suspended, Invalid }

// The producer retains deferred input. Only a committed drain consumes facts.
// No priority reordering across an identity's sequence, including death.
public sealed class Ingress
{
    public const int Capacity=4096, Reserve=256, Budget=64;
    readonly Queue<Fact> queue=new();
    public int Pending=>queue.Count;
    public long Deferred {get;private set;}
    public long Rejected {get;private set;}
    public bool Suspended {get;private set;}
    public ulong Affected {get;private set;}
    // Accepted facts that contradict the previous medical state. The subject's own record is marked incomplete.
    public long Gaps {get;private set;}
    public IReadOnlyCollection<Fact> Queued=>queue;
    internal long Oldest=>queue.TryPeek(out var f) ? f.Time : long.MaxValue;
    long last=-1;
    long step=-1;
    int spent;

    static bool Critical(LifeEvent kind)=>kind is LifeEvent.Death or LifeEvent.Missing or
        LifeEvent.Held or LifeEvent.Released or LifeEvent.Injury or LifeEvent.Knockout or LifeEvent.Awoke;

    public Admission Offer(Fact f)
    {
        if(Suspended) return Admission.Suspended;
        if(f.Subject==0 || f.Sequence<=0 || f.Time<0 || f.Time<last || f.Tick<0 || !Enum.IsDefined(f.Kind) ||
            f.Injury is {} injury && (injury.Name==null || injury.Name.Length>128)) return Admission.Invalid;
        if(!Critical(f.Kind) && Pending>=Capacity-Reserve)
        {
            if(Deferred<long.MaxValue) Deferred++;
            return Admission.Backpressure;
        }
        if(Pending==Capacity)
        {
            Halt(f.Subject);
            return Admission.Suspended;
        }
        queue.Enqueue(f);
        last=f.Time;
        return Admission.Buffered;
    }
    void Halt(ulong subject)
    {
        Suspended=true;
        Rejected++;
        Affected=subject;
    }
    public int Drain(Society world,long schedulerStep)
    {
        if(schedulerStep<0 || schedulerStep<step) throw new ArgumentOutOfRangeException(nameof(schedulerStep));
        if(step!=schedulerStep) {step=schedulerStep; spent=0;}
        int n=0;
        while(!Suspended && spent<Budget && queue.TryPeek(out var f) && f.Time<=step)
        {
            if(world.Time>f.Time) { Halt(f.Subject); break; }
            world.Advance(f.Time);
            var outcome=world.Observe(f);
            if(outcome is not (Result.Accepted or Result.Duplicate or Result.Gap))
            { Halt(f.Subject); break; }
            queue.Dequeue();
            n++;
            spent++;
            // One person's unseen change must never stop everyone else's history.
            if(outcome==Result.Gap && Gaps<long.MaxValue) Gaps++;
        }
        // The social clock waits for queued facts, then rejoins the scheduler.
        if(!Suspended && Oldest>step && world.Time<step) world.Advance(step);
        return n;
    }
    sealed record Snapshot(Fact[] Rows,long Last,long Step,int Spent,long Deferred,long Rejected,ulong Affected,long Gaps);
    internal byte[] Save()=>JsonSerializer.SerializeToUtf8Bytes(new Snapshot(queue.ToArray(),last,step,spent,Deferred,Rejected,Affected,Gaps));
    internal static Ingress Load(byte[] data)
    {
        Snapshot s;
        try { s=JsonSerializer.Deserialize<Snapshot>(data)??throw new InvalidDataException(); }
        catch(JsonException ex) {throw new InvalidDataException("Invalid ingress",ex);}
        if(s.Rows==null || s.Rows.Length>Capacity || s.Step< -1 || s.Last< -1 || s.Spent is <0 or >Budget ||
            s.Deferred<0 || s.Gaps<0 || s.Rejected is <0 or >1 || (s.Rejected==0)!=(s.Affected==0)) throw new InvalidDataException();
        var q=new Ingress();
        foreach(var f in s.Rows) if(q.Offer(f)!=Admission.Buffered) throw new InvalidDataException();
        if(q.Pending!=0 && s.Last!=q.last) throw new InvalidDataException();
        q.last=s.Last; q.step=s.Step; q.spent=s.Spent; q.Deferred=s.Deferred;
        q.Rejected=s.Rejected; q.Affected=s.Affected; q.Gaps=s.Gaps; q.Suspended=s.Rejected>0;
        return q;
    }
}
