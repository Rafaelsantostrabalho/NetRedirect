namespace NetRedirect.Engine;

internal enum FailoverStateWriteStage
{
    AfterTemporaryFileFlushed,
    DuringBackupCopy,
    AfterBackupPublished,
    BeforeReplace,
    AfterReplace
}