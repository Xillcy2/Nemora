namespace Nemora.Communities;

public enum Finding { Occupied, NoEligibleCandidate, Decentralized, Recommendation }
public readonly record struct Candidate(ulong Id,ulong Faction,bool Eligible,int Support,int Experience,
    int Resources,int Mandate,Origin Origin);
public readonly record struct Merit(ulong Id,bool Eligible,int Support,int Experience,int Resources,int Mandate)
{
    public int Score=>Support+Experience+Resources+Mandate;
}
public sealed record Review(ulong Faction,Policy Policy,Finding Finding,ulong? Proposed,Merit[] Scores,Origin Origin);

public sealed partial class Region
{
    // A vacancy is explicit synthetic input. A review never creates a leader or changes a hierarchy.
    public Result ReviewVacancy(ulong faction,bool vacant,Origin origin,ReadOnlySpan<Candidate> candidates,out Review? review)
    {
        review=null;
        if(origin!=Origin.Synthetic) return Result.Restricted;
        if(!factions.TryGetValue(faction,out var policy)) return Result.Unknown;
        if(candidates.Length>256) return Result.Full;
        var ids=new HashSet<ulong>();
        var scores=new Merit[candidates.Length];
        var (support,experience,resources,mandate)=policy switch
        {
            Policy.Military=>(2,6,1,1),
            Policy.Communal=>(6,2,1,1),
            Policy.Religious=>(2,1,1,6),
            Policy.Trading=>(1,2,6,1),
            _=>(0,0,0,0)
        };
        int index=0;
        foreach(var c in candidates)
        {
            if(c.Origin!=Origin.Synthetic) return Result.Restricted;
            if(c.Id==0 || !ids.Add(c.Id) || c.Faction!=faction || c.Support is <0 or >100 ||
                c.Experience is <0 or >100 || c.Resources is <0 or >100 || c.Mandate is <0 or >100)
                return Result.Invalid;
            scores[index++]=new(c.Id,c.Eligible,c.Support*support,c.Experience*experience,
                c.Resources*resources,c.Mandate*mandate);
        }
        Array.Sort(scores,(a,b)=>a.Id.CompareTo(b.Id));
        Merit? top=null;
        foreach(var m in scores)
            if(m.Eligible && m.Score>0 && (top==null || m.Score>top.Value.Score)) top=m;
        var finding=!vacant ? Finding.Occupied : policy==Policy.Decentralized ? Finding.Decentralized :
            top==null ? Finding.NoEligibleCandidate : Finding.Recommendation;
        review=new(faction,policy,finding,finding==Finding.Recommendation ? top?.Id : null,scores,Origin.Synthetic);
        return Result.Accepted;
    }
}
