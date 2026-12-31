namespace CodeWalker.GameFiles;

/// <summary>
/// Shows an entity or an archetype in a world view, without looking at it again each frame. So it has to be told of every
/// change that can be seen there.
/// </summary>
public interface IWorldObserver
{
    /// <summary>Only makes a note, because any thread may call it, and in the middle of a change.</summary>
    void Changed();
}
