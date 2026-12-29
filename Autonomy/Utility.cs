namespace Nemora.Autonomy;

[Flags]
public enum Origin { Unspecified=0, Synthetic=1, Unknown=2, PlayerOutcome=4, External=8 }
public enum Goal { Wait, Work, Rest, Eat }
public enum Condition { Unknown, Ready, Missing, Held, Unconscious, Dead }
public enum Reason { Eligible, Unavailable, Unknown, Stale, Refused, NoStock, NoAccess, Risk, Cooldown }
public enum Finish { None, Completed, Failed, Cancelled, Expired, Interrupted, Switched, Died }

public readonly record struct Personality(int Diligence, int Caution, int Sociability, int Duty, int Persistence);
public readonly record struct Needs(int Hunger, int Fatigue, int Insecurity);

// All signals are authored offline for one observer. No global or game state is consulted.
public readonly record struct Signals(ulong Owner, long Revision, long Observed, long Until,
    Condition Condition, Needs Needs, int Food, Origin Origin);

public readonly record struct Option(ulong Owner, Goal Goal, long Until, int Duration,
    bool Access, bool Willing, int Risk, int Reward, int Trust, int Experience, int FactionNeed, Origin Origin, ulong Opportunity=1);

public readonly record struct Contributions(int Relief, int Resources, int Disposition, int Relationship,
    int Evidence, int Faction, int Danger, int Switching)
{
    public int Total => Relief + Resources + Disposition + Relationship + Evidence + Faction + Danger + Switching;
}

public readonly record struct Evaluation(Goal Goal, Reason Reason, Contributions Terms);
public readonly record struct Plan(ulong Owner, ulong Opportunity, Goal Goal, long Revision, long Started, long Deadline, int Duration,
    int Progress, long LastProgress);
public sealed record Decision(ulong Owner, long Time, long Revision, Plan? Active, Finish Previous,
    Evaluation[] Scores);

public static class Utility
{
    public static Origin Combine(params ReadOnlySpan<Origin> sources)
    {
        Origin result=0;
        foreach(var value in sources) result |= value==0 ? Origin.Unknown : value;
        return result==0 ? Origin.Unknown : result;
    }

    internal static bool Percent(int n)=>n is >=0 and <=100;
    internal static bool Signed(int n)=>n is >=-100 and <=100;
    internal static bool Valid(Personality p)=>Signed(p.Diligence) && Percent(p.Caution) &&
        Signed(p.Sociability) && Signed(p.Duty) && Percent(p.Persistence);

    internal static bool Valid(Signals s, Option[] options, long now)
    {
        if (s.Owner==0 || s.Revision<=0 || s.Origin!=Origin.Synthetic || s.Observed<0 ||
            s.Observed>now || s.Until<=s.Observed || !Enum.IsDefined(s.Condition) ||
            !Percent(s.Needs.Hunger) || !Percent(s.Needs.Fatigue) || !Percent(s.Needs.Insecurity) ||
            s.Food<0 || options.Length>3) return false;
        int used=0;
        foreach(var o in options)
        {
            if(o.Opportunity==0 || o.Owner!=s.Owner || o.Origin!=Origin.Synthetic || o.Goal is < Goal.Work or > Goal.Eat ||
                o.Duration<=0 || o.Until<=s.Observed || o.Until>s.Until || !Percent(o.Risk) ||
                !Signed(o.Reward) || !Signed(o.Trust) || !Signed(o.Experience) || !Signed(o.FactionNeed))
                return false;
            int flag=1<<(int)o.Goal;
            if((used&flag)!=0) return false;
            used|=flag;
        }
        return true;
    }

    internal static Evaluation Score(Goal goal, Personality p, Signals s, Option[] options,
        Plan? current, long cooldown, long now)
    {
        Evaluation Reject(Reason reason)=>new(goal,reason,default);
        if(goal==Goal.Wait) return new(goal,Reason.Eligible,default);
        if(s.Condition!=Condition.Ready) return Reject(Reason.Unavailable);
        if(now>=s.Until) return Reject(Reason.Stale);
        Option o=default;
        foreach(var choice in options) if(choice.Goal==goal) o=choice;
        if(o.Goal==Goal.Wait) return Reject(Reason.Unknown);
        if(now>=o.Until) return Reject(Reason.Stale);
        if(!o.Willing) return Reject(Reason.Refused);
        if(!o.Access) return Reject(Reason.NoAccess);
        if(goal==Goal.Eat && s.Food==0) return Reject(Reason.NoStock);
        if(now<cooldown) return Reject(Reason.Cooldown);
        if(o.Risk>100-p.Caution) return Reject(Reason.Risk);
        int remaining=o.Duration-(current is {} plan && plan.Goal==goal ? plan.Progress : 0);
        if(o.Until-now<=remaining) return Reject(Reason.Stale);

        int relief=goal switch
        {
            Goal.Work=>s.Needs.Insecurity/2 + (s.Food==0 ? s.Needs.Hunger/4 : 0) - s.Needs.Fatigue/4,
            Goal.Rest=>s.Needs.Fatigue/2,
            Goal.Eat=>s.Needs.Hunger/2,
            _=>0
        };
        int personality=goal switch { Goal.Work=>p.Diligence/4, Goal.Rest=>-p.Diligence/8, _=>0 };
        int switching=current is {} active && active.Goal!=goal ? -p.Persistence/5 : 0;
        return new(goal,Reason.Eligible,new(relief,o.Reward,personality,o.Trust*p.Sociability/500,
            o.Experience/5,o.FactionNeed*p.Duty/500,-o.Risk*(100+p.Caution)/100,switching));
    }
}
