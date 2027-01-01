namespace Lunar.Desktop.Shell;

/// <summary>What the island shows can take part in its movement (ADR-0035). Called on the UI thread, once per drawn frame.</summary>
internal interface IIslandMotionContent
{
    /// <summary>A movement starts. The content already has its final layout and keeps it until <see cref="EndMotion"/>.</summary>
    void BeginMotion();

    /// <param name="grown">0 at the closed pill, 1 at the open panel; slightly above 1 while the spring goes past.</param>
    /// <param name="scale">The outline's width as a part of the panel's width.</param>
    void Move(double grown, double scale);

    void EndMotion();
}
