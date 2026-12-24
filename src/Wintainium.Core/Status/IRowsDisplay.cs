namespace Wintainium.Core.Status;

/// <summary>
/// Shows a refresh while it runs: first the rows made from the saved lookups, then each answer.
/// Called from any thread; each call returns when the change is made.
/// </summary>
public interface IRowsDisplay
{
    /// <summary>The rows known without asking anyone. Those being looked up have <see cref="AppRow.Checking"/> set.</summary>
    void Show(IReadOnlyList<AppRow> rows);

    /// <summary>
    /// An answer came in: the display calls <see cref="AppRow.Take"/> on <paramref name="shown"/>
    /// with <paramref name="fresh"/>, on its own thread.
    /// </summary>
    void Update(AppRow shown, AppRow fresh);
}
