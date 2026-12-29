namespace Nemora.Social;

public enum EntityKind { Person, Squad, Town, Faction }
public readonly record struct Entity(ulong Id, EntityKind Kind = EntityKind.Person)
{
    internal bool Valid => Id != 0 && Enum.IsDefined(Kind);
}

public readonly record struct Attitude(int Trust = 0, int Fear = 0, int Respect = 0,
    int Affection = 0, int Resentment = 0, int Loyalty = 0, int Familiarity = 0,
    int Obligation = 0, int Ideology = 0, int Dependency = 0)
{
    internal Attitude Fade(long steps)
    {
        int Reduce(int v) => (int)(Math.Sign(v) * Math.Max(0L, Math.Min(100L, Math.Abs((long)v)) - steps));
        return new(Reduce(Trust), Reduce(Fear), Reduce(Respect), Reduce(Affection),
            Reduce(Resentment), Reduce(Loyalty), Reduce(Familiarity), Reduce(Obligation),
            Reduce(Ideology), Reduce(Dependency));
    }
}

public readonly record struct Relationship(Entity From, Entity To, long Revision, long Changed, Attitude Values);

public sealed partial class Society
{
    readonly Dictionary<Entity, Dictionary<Entity, Relationship>> links = new();
    public Relationship? RelationshipOf(Entity from, Entity to)
    {
        if (!links.TryGetValue(from, out var edges) || !edges.TryGetValue(to, out var edge)) return null;
        return edge with { Values = edge.Values.Fade((Time - edge.Changed) / Period) };
    }

    // Absolute observations, ordered independently for each directed pair.
    public Outcome Set(Relationship edge)
    {
        if (!edge.From.Valid || !edge.To.Valid || edge.From == edge.To || edge.Changed != Time ||
            edge.Revision <= 0 || edge.Values != edge.Values.Fade(0)) return Outcome.Invalid;
        if (!links.TryGetValue(edge.From, out var edges))
        {
            if (links.Count >= Limit) return Outcome.Full;
            edges = new();
        }
        if (edges.TryGetValue(edge.To, out var prior))
        {
            if (prior == edge) return Outcome.Duplicate;
            if (edge.Revision != prior.Revision + 1) return Outcome.Invalid;
        }
        else
        {
            if (edge.Revision != 1) return Outcome.Invalid;
            if (edges.Count >= EdgeLimit) return Outcome.Full;
        }
        links[edge.From] = edges;
        edges[edge.To] = edge;
        return Outcome.Accepted;
    }
}
