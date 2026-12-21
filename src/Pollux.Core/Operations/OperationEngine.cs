namespace Pollux.Core.Operations;

/// <summary>
/// Who copies and moves (files.operationEngine): "pollux" is Pollux's own Transfer queue, "windows" the shell's copy
/// dialogs. Any other value means "pollux".
/// </summary>
public static class OperationEngine
{
    public const string Pollux = "pollux";
    public const string Windows = "windows";
}
