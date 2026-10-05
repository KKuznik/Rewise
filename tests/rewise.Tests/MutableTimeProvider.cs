namespace rewise.Tests;

// A clock the test moves by hand, so a job can pass its lease or retry delay without rewriting rows.
// Swap it into a host with ConfigureTestServices:
//   services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
// Thread-safe: racing workers read it in parallel while the test advances it.
public sealed class MutableTimeProvider(DateTimeOffset start) : TimeProvider
{
    private long _utcTicks = start.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void Advance(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
}
