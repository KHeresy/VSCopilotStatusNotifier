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
    public static TaskbarFlashRequest UntilForeground => new(0x00000002 | 0x0000000C, 0);
    public static TaskbarFlashRequest Limited => new(0x00000002, 3);
}

internal sealed class TaskbarAttentionPolicy
{
    private bool _attentionActive;
    private bool _continuous;
    private bool _failureNotified;

    public TaskbarFlashRequest? Update(CopilotActivity activity, bool isForeground)
    {
        if (activity == CopilotActivity.Failed)
        {
            if (isForeground)
            {
                return Stop();
            }

            if (_failureNotified)
            {
                return null;
            }

            _failureNotified = true;
            _attentionActive = true;
            _continuous = false;
            return TaskbarFlashRequest.Limited;
        }

        _failureNotified = false;

        var shouldFlash = !isForeground &&
                          (activity == CopilotActivity.WaitingForAnswer ||
                           activity == CopilotActivity.WaitingForPermission);
        if (shouldFlash)
        {
            if (_attentionActive && _continuous)
            {
                return null;
            }

            _attentionActive = true;
            _continuous = true;
            return TaskbarFlashRequest.UntilForeground;
        }

        return Stop();
    }

    public TaskbarFlashRequest? Reset()
    {
        _failureNotified = false;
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
