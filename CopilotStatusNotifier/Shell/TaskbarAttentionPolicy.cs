namespace CopilotStatusNotifier;

internal readonly struct TaskbarFlashRequest
{
    private TaskbarFlashRequest(uint flags, uint count)
    {
        Flags = flags;
        Count = count;
    }

    public uint Flags { get; }
    public uint Count { get; }

    public static TaskbarFlashRequest Stop => new(0x00000000, 0);
    public static TaskbarFlashRequest UntilForeground => new(0x00000003 | 0x0000000C, 0);
    public static TaskbarFlashRequest Limited => new(0x00000003, 3);
}

internal sealed class TaskbarAttentionPolicy
{
    private bool _attentionActive;
    private bool _continuous;
    private CopilotActivity? _limitedActivity;

    public TaskbarFlashRequest? Update(CopilotActivity activity, bool flashEnabled)
    {
        if (_limitedActivity != activity)
        {
            _limitedActivity = null;
        }

        if (!flashEnabled)
        {
            return Stop();
        }

        if (activity == CopilotActivity.WaitingForAnswer ||
            activity == CopilotActivity.WaitingForPermission ||
            activity == CopilotActivity.WaitingForAction)
        {
            if (_attentionActive && _continuous)
            {
                return null;
            }

            _attentionActive = true;
            _continuous = true;
            return TaskbarFlashRequest.UntilForeground;
        }

        if (_limitedActivity == activity)
        {
            return null;
        }

        _limitedActivity = activity;
        _attentionActive = true;
        _continuous = false;
        return TaskbarFlashRequest.Limited;
    }

    public TaskbarFlashRequest? Reset()
    {
        _limitedActivity = null;
        return Stop();
    }

    private TaskbarFlashRequest? Stop()
    {
        if (!_attentionActive)
        {
            _continuous = false;
            return null;
        }

        _attentionActive = false;
        _continuous = false;
        return TaskbarFlashRequest.Stop;
    }
}
