namespace Nemora.Scale;

public enum Level : byte { None, Background, Regional, Loaded, Urgent }

// Decides who is reviewed at each step. Work counts drive it, never elapsed time.
// Rebuilt from the loaded world after a restart, so it is not part of a checkpoint.
public sealed class Attention
{
    public const int Budget=64, Protected=16;
    // Steps between reviews at 55 steps per game minute: daily, hourly, every ten minutes, every step.
    static readonly long[] Periods=[0,79200,3300,550,1];
    public const long UrgentSteps=550;
    readonly record struct Entry(Level Base,int Region,long Due,long Until);
    readonly record struct Slot(long Due,int Region,ulong Id) : IComparable<Slot>
    {
        public int CompareTo(Slot o)
        {
            int n=Due.CompareTo(o.Due);
            if(n==0) n=Region.CompareTo(o.Region);
            return n==0 ? Id.CompareTo(o.Id) : n;
        }
    }
    readonly Dictionary<ulong,Entry> entries=new();
    readonly SortedSet<Slot>[] queues=[new(),new(),new(),new(),new()];
    readonly int capacity;
    long step=-1;
    int spent, spentUrgent;
    public int Count=>entries.Count;
    public long Reviews {get;private set;}
    public long WorstLag {get;private set;}
    public Attention(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        this.capacity=capacity;
    }
    static Level Queue(Entry e)=>e.Until>=0 ? Level.Urgent : e.Base;
    void Remove(ulong id,Entry e)=>queues[(int)Queue(e)].Remove(new(e.Due,e.Region,id));
    void Put(ulong id,Entry e)
    {
        entries[id]=e;
        queues[(int)Queue(e)].Add(new(e.Due,e.Region,id));
    }
    // A stable phase spreads people who arrive together across the whole period.
    static long First(ulong id,long now,Level level)
        =>now+1+(long)((id*0x9E3779B97F4A7C15UL>>32)%(ulong)Periods[(int)level]);

    public bool Place(ulong id,int region,Level level,long now)
    {
        if(id==0 || now<0 || level>Level.Loaded) throw new ArgumentException(nameof(level));
        if(entries.TryGetValue(id,out var old))
        {
            if(old.Base==level && old.Region==region) return true;
            Remove(id,old);
            entries.Remove(id);
        }
        if(level==Level.None) return true;
        if(entries.Count>=capacity) return false;
        Put(id,new(level,region,old.Until>0 ? old.Due : First(id,now,level),old.Until>0 ? old.Until : -1));
        return true;
    }
    public bool Raise(ulong id,long now)
    {
        if(!entries.TryGetValue(id,out var e)) return false;
        Remove(id,e);
        Put(id,e with {Due=now+1,Until=now+UrgentSteps});
        return true;
    }
    public void Resolve(ulong id,long now)
    {
        if(!entries.TryGetValue(id,out var e) || e.Until<0) return;
        Remove(id,e);
        Put(id,e with {Due=First(id,now,e.Base),Until=-1});
    }
    // Urgent work leads but cannot consume the protected share while others are overdue.
    // Below it, the earliest due time plus its own period wins, so no level can starve.
    public int Take(long now,Span<ulong> into)
    {
        if(now<step) throw new ArgumentOutOfRangeException(nameof(now));
        if(now!=step) {step=now; spent=spentUrgent=0;}
        int n=0;
        while(n<into.Length && spent<Budget)
        {
            int pick=-1;
            long best=long.MaxValue;
            for(int i=(int)Level.Background;i<=(int)Level.Loaded;i++)
                if(queues[i].Count>0 && queues[i].Min is var s && s.Due<=now && s.Due+Periods[i]<best)
                { best=s.Due+Periods[i]; pick=i; }
            bool urgent=queues[(int)Level.Urgent].Count>0 && queues[(int)Level.Urgent].Min.Due<=now;
            if(urgent && (pick<0 || spentUrgent<Budget-Protected)) {pick=(int)Level.Urgent; spentUrgent++;}
            if(pick<0) break;
            var slot=queues[pick].Min;
            var e=entries[slot.Id];
            Remove(slot.Id,e);
            WorstLag=Math.Max(WorstLag,now-slot.Due);
            Put(slot.Id,e.Until>=0 && now<e.Until ? e with {Due=now+1} : e with {Due=now+Periods[(int)e.Base],Until=-1});
            into[n++]=slot.Id;
            spent++;
            Reviews++;
        }
        return n;
    }
}
