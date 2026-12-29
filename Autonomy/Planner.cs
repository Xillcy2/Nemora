namespace Nemora.Autonomy;

public enum Update { Accepted, Invalid, Full, Stale, Restricted, Terminal }
public enum Report { Progress, Failure, Cancel }

// Per-world, offline only. A progress receipt is a fixture observation, never a request to act.
public sealed partial class Planner
{
    sealed class Actor(Personality personality, Signals input, Option[] options)
    {
        public readonly Personality Personality=personality;
        public Signals Input=input;
        public Option[] Options=options;
        public Plan? Current;
        public Finish Last;
        public readonly long[] Cooldown=new long[4];
        public long Due=-1;
        public int Consumed;
    }
    readonly Dictionary<ulong,Actor> actors=new();
    readonly SortedSet<(long Due,ulong Owner)> queue=new();
    public int Capacity { get; }
    public int Budget { get; }
    public long CooldownTicks { get; }
    public long Time { get; private set; }
    int spent;
    public long Coalesced { get; private set; }
    public long Evaluations { get; private set; }
    public int Scheduled=>queue.Count;
    public bool Backlogged=>queue.Count>0 && queue.Min.Due<=Time;

    public Planner(int capacity=1000,int budget=16,long cooldownTicks=10)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budget);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cooldownTicks);
        Capacity=capacity;
        Budget=budget;
        CooldownTicks=cooldownTicks;
    }

    public void Advance(long time)
    {
        if(time<Time) throw new ArgumentOutOfRangeException(nameof(time));
        if(time>Time) spent=0;
        Time=time;
    }

    void Schedule(Actor a,long due)
    {
        if(a.Due>=0) queue.Remove((a.Due,a.Input.Owner));
        a.Due=due;
        if(due>=0) queue.Add((due,a.Input.Owner));
    }

    public Update Submit(Personality profile, Origin profileOrigin, Signals input, params ReadOnlySpan<Option> choices)
    {
        if(profileOrigin!=Origin.Synthetic || input.Origin!=Origin.Synthetic) return Update.Restricted;
        foreach(var o in choices) if(o.Origin!=Origin.Synthetic) return Update.Restricted;
        if(choices.Length>3 || !Utility.Valid(profile)) return Update.Invalid;
        var options=choices.ToArray();
        if(!Utility.Valid(input,options,Time)) return Update.Invalid;
        if(input.Until<=Time) return Update.Stale;
        Array.Sort(options,(a,b)=>a.Goal.CompareTo(b.Goal));
        if(actors.TryGetValue(input.Owner,out var actor))
        {
            if(actor.Input.Condition==Condition.Dead) return Update.Terminal;
            if(input.Revision<=actor.Input.Revision || input.Observed<actor.Input.Observed) return Update.Stale;
            if(profile!=actor.Personality) return Update.Invalid;
            if(actor.Current is {} current)
            {
                if(input.Condition==Condition.Dead) Stop(actor,Finish.Died);
                else if(current.Deadline<=Time) Stop(actor,Finish.Expired);
                else if(input.Condition!=Condition.Ready || !options.Any(o=>o.Goal==current.Goal && o.Opportunity==current.Opportunity && o.Duration==current.Duration))
                    Stop(actor,Finish.Interrupted);
            }
            if(actor.Due>=0 && actor.Due<=Time && Coalesced<long.MaxValue) Coalesced++;
            actor.Input=input;
            actor.Options=options;
            actor.Consumed=0;
        }
        else
        {
            if(actors.Count>=Capacity) return Update.Full;
            actor=new(profile,input,options);
            actors.Add(input.Owner,actor);
        }
        if(input.Condition==Condition.Dead) actor.Last=Finish.Died;
        Schedule(actor,input.Condition==Condition.Dead ? -1 :
            actor.Due>=0 && actor.Due<Time ? actor.Due : Time);
        return Update.Accepted;
    }

    public Plan? Active(ulong owner) => actors.TryGetValue(owner,out var a) && a.Current is {} p &&
        p.Deadline>Time && p.Revision==a.Input.Revision ? p : null;
    public Finish Last(ulong owner) => actors[owner].Last;
    public int Food(ulong owner) => actors[owner].Input.Food-actors[owner].Consumed;

    void Stop(Actor a, Finish finish)
    {
        if(a.Current is not {} current) return;
        if(finish==Finish.Completed && current.Goal==Goal.Eat) a.Consumed++;
        if(finish is Finish.Failed or Finish.Cancelled or Finish.Completed or Finish.Expired)
            a.Cooldown[(int)current.Goal]=Time>long.MaxValue-CooldownTicks ? long.MaxValue : Time+CooldownTicks;
        a.Last=finish;
        a.Current=null;
    }

    public bool Receive(ulong owner,Plan expected,Report report,Origin origin)
    {
        if(origin!=Origin.Synthetic || !Enum.IsDefined(report) || Active(owner) is not {} p || p!=expected)
            return false;
        var a=actors[owner];
        if(report==Report.Progress)
        {
            if(p.LastProgress>=Time) return false;
            if(p.Progress+1<p.Duration)
            {
                a.Current=p with { Progress=p.Progress+1,LastProgress=Time };
                return true;
            }
            Stop(a,Finish.Completed);
        }
        else Stop(a,report==Report.Cancel ? Finish.Cancelled : Finish.Failed);
        Schedule(a,Time);
        return true;
    }

    public Decision[] EvaluateDue()
    {
        var decisions=new List<Decision>();
        while(spent<Budget && Backlogged)
        {
            var a=actors[queue.Min.Owner];
            Schedule(a,-1);
            spent++;
            if(Evaluations<long.MaxValue) Evaluations++;
            if(a.Current is {} current && current.Deadline<=Time) Stop(a,Finish.Expired);
            var input=a.Input with {Food=Food(a.Input.Owner)};
            // Once the current plan is impossible there is nothing left to switch away from.
            if(a.Current is {} prior && Utility.Score(prior.Goal,a.Personality,input,a.Options,
                prior,a.Cooldown[(int)prior.Goal],Time).Reason!=Reason.Eligible)
                Stop(a,Finish.Interrupted);
            var scores=new Evaluation[4];
            int best=0;
            for(int i=0;i<scores.Length;i++)
            {
                scores[i]=Utility.Score((Goal)i,a.Personality,input,a.Options,a.Current,a.Cooldown[i],Time);
                // Strict comparison keeps waiting at zero and makes ties independent of option order.
                if(scores[i].Reason==Reason.Eligible && scores[i].Terms.Total>scores[best].Terms.Total) best=i;
            }
            var selected=(Goal)best;
            if(a.Current is {} old && old.Goal!=selected)
                Stop(a,scores[(int)old.Goal].Reason==Reason.Eligible ? Finish.Switched : Finish.Interrupted);
            if(selected!=Goal.Wait)
            {
                var option=a.Options.Single(o=>o.Goal==selected);
                a.Current=a.Current is {} continued ?
                    continued with {Revision=input.Revision,Deadline=option.Until} :
                    new(input.Owner,option.Opportunity,selected,input.Revision,Time,option.Until,option.Duration,0,Time);
            }
            long next=a.Current?.Deadline ?? -1;
            foreach(long end in a.Cooldown)
                if(end>Time && end<input.Until && (next<0 || end<next)) next=end;
            Schedule(a,next);
            decisions.Add(new(input.Owner,Time,input.Revision,a.Current,a.Last,scores));
        }
        return decisions.ToArray();
    }
}
