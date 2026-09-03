namespace Domec.DPS.Persistence.SqlSugar;

/// <summary>
/// Fail-closed marker shared by the offline Updater and Server startup.  A marker means
/// a multi-file restore did not reach its durable completion point, so Runtime must not
/// open either database until the Updater has restored the pre-operation snapshot.
/// </summary>
public static class DataRootRecoveryGuard
{
    public const string RestoreJournalFileName = ".dps-restore-incomplete.json";
    public const string UpgradeJournalFileName = ".dps-upgrade-incomplete.json";

    public static string GetRestoreJournalPath(string dataRoot) =>
        Path.Combine(Path.GetFullPath(dataRoot), RestoreJournalFileName);

    public static string GetUpgradeJournalPath(string dataRoot) =>
        Path.Combine(Path.GetFullPath(dataRoot), UpgradeJournalFileName);

    public static void ThrowIfRestoreIncomplete(string dataRoot)
    {
        var journalPath = GetRestoreJournalPath(dataRoot);
        if (File.Exists(journalPath))
        {
            throw new InvalidOperationException(
                $"DPS startup refused: incomplete restore journal exists at '{journalPath}'. " +
                "Run the Updater recover-restore command before starting Runtime.");
        }

        var upgradeJournalPath = GetUpgradeJournalPath(dataRoot);
        if (File.Exists(upgradeJournalPath))
        {
            throw new InvalidOperationException(
                $"Data root contains an incomplete upgrade journal at '{upgradeJournalPath}'. " +
                "Runtime startup is refused until Domec.DPS.Updater recover-upgrade completes.");
        }
    }
}
