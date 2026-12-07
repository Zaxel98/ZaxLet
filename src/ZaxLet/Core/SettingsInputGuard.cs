namespace ZaxLet;

/// <summary>Pure guards preventing background Settings re-renders from dropping or committing half-typed text.</summary>
public static class SettingsInputGuard
{
    public static bool ShouldDeferRender(bool isEditingText) => isEditingText;

    public static bool ShouldCommitOnBlur(bool commitOnBlur, bool isTearingDown) => commitOnBlur && !isTearingDown;

    public static bool ShouldTriggerSearch(bool explicitSubmit, string text) => explicitSubmit && !string.IsNullOrWhiteSpace(text);
}
