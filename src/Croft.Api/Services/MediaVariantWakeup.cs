namespace Croft.Api.Services;

/// <summary>
/// The line an upload signals so that <see cref="MediaVariantService"/> makes the new image's variants at once instead of at
/// its next tick. In-process only: the tick covers uploads through other instances.
/// </summary>
public interface IMediaVariantWakeup
{
    void Wake();

    /// <summary>Completes on the next <see cref="Wake"/>; capture it before a tick so that a wake during the tick is not lost.</summary>
    Task Next { get; }
}

public sealed class MediaVariantWakeup : IMediaVariantWakeup
{
    private readonly Lock _gate = new();
    private TaskCompletionSource _signalled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Wake()
    {
        lock (_gate)
        {
            _signalled.TrySetResult();
            _signalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public Task Next
    {
        get
        {
            lock (_gate)
            {
                return _signalled.Task;
            }
        }
    }
}
