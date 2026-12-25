using Wintainium.Core.SelfInstall;

namespace Wintainium.Core.Install;

/// <summary>Changes made to an app folder so far, each with the step that takes it back.</summary>
internal sealed class ChangeStack
{
    private readonly Stack<(string Path, Action Undo)> changes = new();

    public void Push(string path, Action undo) => changes.Push((path, undo));

    /// <summary>Takes every change back, newest first. Returns what could not be put back.</summary>
    public IReadOnlyList<string> Undo(Action<TimeSpan>? sleep = null)
    {
        var failed = new List<string>();
        while (changes.TryPop(out (string Path, Action Undo) change))
        {
            try
            {
                if (failed.Count == 0)
                {
                    // antivirus may still be scanning a file that was just written
                    LockRetry.Run(change.Undo, sleep);
                }
                else
                {
                    change.Undo(); // waited long enough already
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(change.Path);
            }
        }

        return failed;
    }
}
