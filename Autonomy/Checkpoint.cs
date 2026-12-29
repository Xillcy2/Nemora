using System.Security.Cryptography;
using System.Text.Json;

namespace Nemora.Autonomy;

public sealed partial class Planner
{
    sealed record Row(Personality Profile, Signals Input, Option[] Options, Plan? Current, Finish Last,
        long[] Cooldown, long Due, int Consumed);
    sealed record Snapshot(int Capacity,int Budget,long CooldownTicks,long Time,int Spent,long Coalesced,long Evaluations,Row[] Rows);
    const int MaxBytes=64*1024*1024;

    public byte[] Save()
    {
        var rows=actors.OrderBy(p=>p.Key).Select(p=>p.Value)
            .Select(a=>new Row(a.Personality,a.Input,a.Options,a.Current,a.Last,a.Cooldown,a.Due,a.Consumed)).ToArray();
        using var buffer=new MemoryStream((int)Math.Min(32L<<20,256L+actors.Count*992L));
        buffer.Position=36;
        JsonSerializer.Serialize(buffer,new Snapshot(Capacity,Budget,CooldownTicks,Time,spent,Coalesced,Evaluations,rows));
        var data=buffer.ToArray();
        if(data.Length>MaxBytes+36) throw new InvalidDataException();
        "AUT1"u8.CopyTo(data);
        SHA256.HashData(data.AsSpan(36),data.AsSpan(4,32));
        return data;
    }

    public static Planner Load(ReadOnlySpan<byte> bytes,int capacity)
    {
        if(bytes.Length is <38 or >MaxBytes+36 || !bytes.StartsWith("AUT1"u8) ||
            !SHA256.HashData(bytes[36..]).AsSpan().SequenceEqual(bytes[4..36])) throw new InvalidDataException();
        Snapshot s;
        try { s=JsonSerializer.Deserialize<Snapshot>(bytes[36..]) ?? throw new InvalidDataException(); }
        catch(JsonException ex) { throw new InvalidDataException("Invalid planner checkpoint",ex); }
        if(s.Capacity<=0 || s.Capacity>capacity || s.Rows==null || s.Rows.Length>s.Capacity || s.Time<0 ||
            s.Coalesced<0 || s.Evaluations<s.Spent || s.Budget<=0 || s.Spent<0 || s.Spent>s.Budget || s.CooldownTicks<=0) throw new InvalidDataException();
        var planner=new Planner(s.Capacity,s.Budget,s.CooldownTicks) { Time=s.Time, spent=s.Spent, Coalesced=s.Coalesced, Evaluations=s.Evaluations };
        foreach(var r in s.Rows)
        {
            if(r==null || r.Options==null || !Utility.Valid(r.Profile) || !Utility.Valid(r.Input,r.Options,s.Time) ||
                !Enum.IsDefined(r.Last) || r.Cooldown is not {Length:4} || r.Cooldown[0]!=0 ||
                r.Cooldown.Any(t=>t<0) || r.Consumed<0 || r.Consumed>r.Input.Food || r.Due< -1 ||
                (r.Last==Finish.Died)!=(r.Input.Condition==Condition.Dead) ||
                r.Last==Finish.Died && r.Due!=-1) throw new InvalidDataException();
            if(r.Current is {} p)
            {
                if(p.Owner!=r.Input.Owner || p.Goal is <Goal.Work or >Goal.Eat || p.Revision<=0 ||
                    p.Revision>r.Input.Revision || p.Started<0 || p.Started>p.LastProgress ||
                    p.LastProgress>s.Time || p.Deadline<=p.LastProgress || p.Progress<0 || p.Progress>=p.Duration ||
                    p.Progress>p.LastProgress-p.Started || r.Input.Condition!=Condition.Ready || r.Due<0 ||
                    r.Due>p.Deadline || !r.Options.Any(o=>o.Goal==p.Goal && o.Opportunity==p.Opportunity &&
                        o.Duration==p.Duration && (p.Revision!=r.Input.Revision || o.Until==p.Deadline)))
                    throw new InvalidDataException();
                if(p.Revision==r.Input.Revision)
                {
                    var option=r.Options.Single(o=>o.Goal==p.Goal);
                    if(!option.Access || !option.Willing || option.Risk>100-r.Profile.Caution ||
                        p.Goal==Goal.Eat && r.Consumed>=r.Input.Food || r.Cooldown[(int)p.Goal]>p.Started)
                        throw new InvalidDataException();
                }
                else if(r.Due>s.Time) throw new InvalidDataException();
            }
            var actor=new Actor(r.Profile,r.Input,r.Options) {Current=r.Current,Last=r.Last,Consumed=r.Consumed};
            r.Cooldown.CopyTo(actor.Cooldown,0);
            if(!planner.actors.TryAdd(r.Input.Owner,actor)) throw new InvalidDataException();
            planner.Schedule(actor,r.Due);
        }
        if(!planner.Save().AsSpan().SequenceEqual(bytes)) throw new InvalidDataException();
        return planner;
    }
}
