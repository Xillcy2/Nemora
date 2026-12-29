using Nemora.Core;

[assembly:System.Runtime.CompilerServices.InternalsVisibleTo("Nemora.Presentation")]
namespace Nemora.Social;

public sealed partial class Society
{
    public bool CurrentFitting(Source key)
    {
        if (Evidence(key)?.Evidence.Injury is not { After:Limb.Replaced } fitting ||
            histories.Read(key.Subject) is not {} biography || biography.Current.Presence==Presence.Dead)
            return false;
        return !biography.Recent.Any(f=>f.Sequence>key.Sequence && f.Injury?.Part==fitting.Part);
    }

    // A direct, confirmed exchange is separate from scheduled gossip. No queued route is created.
    internal Outcome Spoken(Source source,Meeting m,bool confirmed)
    {
        if (m.Time!=Time || !m.InContact) return Outcome.NoContact;
        if (!m.FactionAccess) return Outcome.Denied;
        if (!Available(m.Speaker) || !Available(m.Recipient)) return Outcome.Unavailable;
        if (!Knows(m.Speaker,source) || Evidence(source)==null) return Outcome.Unknown;
        var prior=journals[m.Speaker][source];
        if (prior.Learned>=Time) return Outcome.TooEarly;
        if (prior.Path.Contains(m.Recipient)) return Outcome.Loop;
        if (prior.Path.Length>HopLimit) return Outcome.TooDistant;
        if (Knows(m.Recipient,source)) return Outcome.Duplicate;
        if (journals.TryGetValue(m.Recipient,out var journal) && journal.Count>=ClaimLimit &&
            journal.Keys.All(k=>Evidence(k)!=null)) return Outcome.Full;
        int trust=RelationshipOf(new(m.Recipient),new(m.Speaker))?.Values.Trust ?? 0;
        int confidence=prior.Confidence*trust*9/1000;
        if (confidence<=0) return Outcome.Distrusted;
        if (!confirmed) return Outcome.Accepted;
        return Store(prior with { Learned=Time, Path=[..prior.Path,m.Recipient], Confidence=confidence });
    }
}
