namespace rewise.Generation;

// Fixed event ids for the generation log lines, so an alert or a Log Analytics query targets an event, not its text.
// A failure is logged once: Warning while the article goes back to the queue, Error once it ends Failed.
public static class GenerationLogEvents
{
    // Warning: a failed attempt with an attempt left; the article is Queued again.
    public static readonly EventId GenerationRequeued = new(2001, nameof(GenerationRequeued));

    // Error: the article ends Failed (Permanent, or no attempt left).
    public static readonly EventId GenerationFailed = new(2002, nameof(GenerationFailed));

    // Error: the generator threw outside its domain, i.e. a bug; logged with exception types and stack, never messages.
    public static readonly EventId GeneratorUnexpectedException = new(2003, nameof(GeneratorUnexpectedException));

    // Information: questions saved, the article is Ready.
    public static readonly EventId GenerationReady = new(2004, nameof(GenerationReady));

    // Warning: another writer changed the article first; this job is dropped.
    public static readonly EventId GenerationJobDropped = new(2005, nameof(GenerationJobDropped));
}
