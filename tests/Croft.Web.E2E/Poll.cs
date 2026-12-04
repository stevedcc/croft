namespace Croft.Web.E2E;

/// <summary>Polls a concrete condition until it holds or a bounded timeout passes.</summary>
internal static class Poll
{
    /// <summary>Polls <paramref name="condition"/> until it holds or the bounded timeout passes. The
    /// delay is the poll interval — the tests wait on real outcomes, never on a blind sleep.</summary>
    public static async Task UntilAsync(
        TimeSpan timeout, Func<Task<bool>> condition, string what, int pollMs = 2000)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!await condition())
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(deadline),
                $"Timed out after {timeout} waiting for {what}.");
            await Task.Delay(TimeSpan.FromMilliseconds(pollMs));
        }
    }
}
