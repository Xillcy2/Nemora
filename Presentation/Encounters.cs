using Nemora.Social;
using Nemora.Core;

namespace Nemora.Presentation;

public enum Scene { Recovery, Rescue }
public enum Exit { Close, Skip, Combat, Unload, Invalidated, Interrupted }
public readonly record struct Encounter(long Visit,long Time,ulong Speaker,ulong Listener,Scene Scene,Source Evidence,
    bool Approached,bool Disclose,bool Present,bool Conscious,bool Free,bool Peaceful,bool Access,bool Enabled,
    bool CameraFree,bool ConversationFree,bool Unframed=false,bool Facing=false,string SubjectName="");
public readonly record struct Key(ulong Speaker,ulong Listener,Scene Scene,Source Evidence);
public sealed record Exchange(Key Key,long Visit,string Text,string Reply,bool Unframed,bool Facing);

// The host alone owns native UI, camera and input. An accepted lease must be released on every exit.
public interface IConversationHost
{
    bool Open(Exchange line);
    void Reply(Exchange line);
    void Close(Exchange line,Exit reason);
}

public sealed partial class Encounters
{
    readonly Dictionary<ulong,(long Visit,long Time)> visits=new();
    readonly HashSet<Key> delivered=new();
    readonly IConversationHost host;
    public Society World { get; }
    public long Cooldown { get; }
    public Exchange? Active {get;private set;}
    public bool Heard=>Active is {} line && delivered.Contains(line.Key);

    public Encounters(Society world,IConversationHost host,long cooldown=10)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cooldown);
        World=world;
        this.host=host;
        Cooldown=cooldown;
    }

    static Key Identity(Encounter e)=>new(e.Speaker,e.Listener,e.Scene,e.Evidence);
    static Meeting Contact(Encounter e)=>new(e.Speaker,e.Listener,e.Time,e.Approached,e.Access);

    Exchange? Validate(Encounter e,bool opening)
    {
        if(e.Visit<=0 || e.Time!=World.Time || e.Speaker==0 || e.Listener==0 || e.Speaker==e.Listener ||
           !e.Approached || !e.Disclose || !e.Present || !e.Conscious || !e.Free || !e.Peaceful ||
           !e.Access || !e.Enabled || !e.CameraFree || !e.ConversationFree ||
           !Ready(e.Speaker) || !Ready(e.Listener)) return null;
        var key=Identity(e);
        if(opening)
        {
            if(delivered.Count>=4096 || delivered.Contains(key)) return null;
            if(visits.TryGetValue(e.Listener,out var last) &&
                (e.Visit<=last.Visit || World.Time-last.Time<Cooldown)) return null;
        }
        else if(Active is not {} line || key!=line.Key || line.Visit!=e.Visit ||
            line.Unframed!=e.Unframed || line.Facing!=(e.Facing && e.Unframed)) return null;

        var account=World.Journal(e.Speaker).FirstOrDefault(x=>x.Claim.Source==e.Evidence);
        if(account==null || account.Claim.Account!=Account.Affirms) return null;
        if(!delivered.Contains(key) && World.Spoken(e.Evidence,Contact(e),false)!=Outcome.Accepted) return null;
        string text,reply;
        switch(e.Scene)
        {
            case Scene.Recovery when e.Speaker==e.Evidence.Subject && !account.Claim.Hearsay &&
                World.CurrentFitting(e.Evidence) &&
                World.RelationshipOf(new(e.Speaker),new(e.Listener))?.Values.Familiarity>0:
                text="They fitted me with a new limb. I’m still getting used to the weight.";
                reply="Good to see you again.";
                break;
            case Scene.Rescue when account.Evidence.Kind==LifeEvent.Rescued &&
                e.Evidence.Subject!=e.Evidence.Origin && e.Speaker!=e.Evidence.Subject &&
                !string.IsNullOrWhiteSpace(e.SubjectName) && e.SubjectName.Length<=64 && !e.SubjectName.Any(char.IsControl):
                text=account.Claim.Hearsay ?  $"I heard they got {e.SubjectName} out alive. That’s all I know." :
                     $"I saw them bring {e.SubjectName} out alive. I was there.";
                reply="Thanks for telling me.";
                break;
            default:return null;
        }
        return new(key,e.Visit,text,reply,e.Unframed,e.Unframed && e.Facing);
    }

    bool Ready(ulong id)=>World.State(id) is {Presence:Presence.Seen,Unconscious:not true,Held:not true};

    public Encounter? Select(IEnumerable<Encounter> options)
    {
        if(Active!=null) return null;
        return options.Where(e=>Validate(e,true)!=null).OrderBy(e=>e.Scene).ThenBy(e=>e.Speaker)
            .ThenBy(e=>e.Listener).ThenBy(e=>e.Evidence.Subject).ThenBy(e=>e.Evidence.Sequence)
            .ThenBy(e=>e.Evidence.Origin).ThenBy(e=>e.Visit).Cast<Encounter?>().FirstOrDefault();
    }

    public bool Open(Encounter fresh)
    {
        if(Active!=null || Validate(fresh,true) is not {} line) return false;
        visits[fresh.Listener]=(fresh.Visit,World.Time);
        Active=line;
        try
        {
            if(host.Open(line)) return true;
            Active=null;
            return false;
        }
        catch { Close(Exit.Interrupted); throw; }
    }

    public bool Recheck(Encounter fresh)
    {
        if(Active==null) return false;
        if(Validate(fresh,false)==Active) return true;
        Close(fresh.Peaceful ? Exit.Invalidated : Exit.Combat);
        return false;
    }

    public bool Confirm(Exchange receipt,Encounter fresh)
    {
        if(Active!=receipt || Heard || !Recheck(fresh)) return false;
        if(World.Spoken(receipt.Key.Evidence,Contact(fresh),true)!=Outcome.Accepted)
        { Close(Exit.Invalidated); return false; }
        delivered.Add(receipt.Key);
        return true;
    }

    public bool Reply(Exchange receipt,Encounter fresh)
    {
        if(Active!=receipt || !Heard || !Recheck(fresh)) return false;
        visits[receipt.Key.Listener]=(receipt.Visit,World.Time);
        Active=null;
        try { host.Reply(receipt); }
        finally { host.Close(receipt,Exit.Close); }
        return true;
    }

    public void Close(Exit reason)
    {
        if(Active is not {} line) return;
        visits[line.Key.Listener]=(line.Visit,World.Time);
        Active=null;
        host.Close(line,reason);
    }
}
