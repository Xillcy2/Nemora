using Nemora.Social;
using Nemora.Core;
using System.Text.Json;

namespace Nemora.Presentation;

public sealed record Note(long Learned,string Subject,string Title,string Source,string Text,string Status);
public sealed record Preview(string Speaker,string Line,string Reply,Note Note);

public static class Journal
{
    public static Note[] Read(Society world,ulong viewer,Func<ulong,string> knownName)
    {
        var notes=new List<Note>();
        foreach(var item in world.Journal(viewer))
        {
            var fact=item.Evidence;
            var text=fact.Kind switch
            {
                LifeEvent.Rescued=>("A rescue","Someone brought them to safety. The account gives no name for the rescuer."),
                LifeEvent.Injury when fact.Injury?.After==Limb.Replaced=>("A new limb","A replacement limb was fitted."),
                LifeEvent.Injury when fact.Injury?.Before==Limb.Replaced=>("A fitting changed","A replacement limb was removed."),
                LifeEvent.Injury when fact.Injury?.After==Limb.Stump=>("A limb lost","The injury resulted in the loss of a limb."),
                LifeEvent.Injury=>("An injury","There was a change in the condition of a limb."),
                LifeEvent.Missing=>("Whereabouts unknown","Their whereabouts were unknown at the time of this account."),
                LifeEvent.Seen=>("A sighting","They were seen alive."),
                LifeEvent.Death=>("A death","Their death was recorded."),
                LifeEvent.Held=>("In custody","They were taken into custody."),
                LifeEvent.Released=>("Released","They left custody."),
                LifeEvent.Faction=>("Allegiance","Their faction membership changed."),
                LifeEvent.Squad=>("Travelling companions","Their squad membership changed."),
                LifeEvent.Knockout=>("Unconscious","They lost consciousness."),
                LifeEvent.Awoke=>("Recovery","They regained consciousness."),
                _=>default
            };
            if(text.Item1==null) continue;
            var c=item.Claim;
            string source=c.Hearsay ? "Told by "+knownName(c.Path[^2]) :
                viewer==fact.Subject ? "Personal memory" : "Witnessed";
            string status=c.Account==Account.Disputes ? "Disputed" :
                !c.Hearsay ? "Firsthand" : c.Path.Length==2 ? "Reported" : "Hearsay";
            notes.Add(new(c.Learned,knownName(fact.Subject),text.Item1,source,
                status=="Disputed" ? "The source disputes this account." : text.Item2,status));
        }
        return notes.ToArray();
    }

    public static string Export(Society world,ulong viewer,Func<ulong,string> knownName)
        => Render(knownName(viewer),Read(world,viewer,knownName),[]);

    // Only synthetic demonstrations include dialogue samples. An actual export has no other views.
    public static string Render(string viewer,Note[] notes,Preview[] samples)
    {
        var assembly=typeof(Journal).Assembly;
        using var stream=assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().Single(n=>n.EndsWith("Journal.html")))!;
        using var reader=new StreamReader(stream);
        return reader.ReadToEnd().Replace("/*PAYLOAD*/",JsonSerializer.Serialize(new { viewer,notes,samples }));
    }
}
