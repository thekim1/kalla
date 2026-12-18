using DotNet.Testcontainers.Containers;

namespace Kalla.TestKit;

/// <summary>
/// A test container's log in the error when its start fails, so a failure under load names its cause (the server never
/// listened, stopped, or was still starting) without a second run (#1559).
/// </summary>
public static class ContainerLog
{
    /// <summary>
    /// The last <paramref name="lines"/> lines of the container's log. Docker's timestamp starts each line, so sorting
    /// interleaves stdout and stderr in time order. A log that can't be read is said so, not thrown.
    /// </summary>
    public static async Task<string> TailAsync(IContainer container, int lines = 40)
    {
        ArgumentNullException.ThrowIfNull(container);
        try
        {
            var (stdout, stderr) = await container.GetLogsAsync(timestampsEnabled: true);
            return string.Join('\n', (stdout + "\n" + stderr).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Order(StringComparer.Ordinal).TakeLast(lines));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return $"(the container's log could not be read: {e.GetType().Name}: {e.Message})";
        }
    }

    /// <summary>
    /// Starts <paramref name="container"/>; when the start or its wait strategy fails, throws an error naming
    /// <paramref name="what"/> with the original as its inner exception and the container's last
    /// <paramref name="lines"/> log lines in its message.
    /// </summary>
    public static async Task StartAsync(IContainer container, string what, int lines = 60)
    {
        ArgumentNullException.ThrowIfNull(container);
        try
        {
            await container.StartAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
        {
            throw new InvalidOperationException(
                $"{what} failed to start ({e.GetType().Name}: {e.Message}). The container's log:\n{await TailAsync(container, lines)}", e);
        }
    }
}
