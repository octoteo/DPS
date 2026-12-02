namespace Domec.DPS.Contracts;

public static class Permissions
{
    public const string ClaimType = "permission";

    public const string ProductionRead = "Production.Read";
    public const string ProductionControl = "Production.Control";
    public const string MaterialRead = "Material.Read";
    public const string MaterialEdit = "Material.Edit";
    public const string BomRead = "Bom.Read";
    public const string BomEdit = "Bom.Edit";
    public const string RecipeRead = "Recipe.Read";
    public const string RecipeEdit = "Recipe.Edit";
    public const string RecipePublish = "Recipe.Publish";
    public const string PalletRead = "Pallet.Read";
    public const string PalletChange = "Pallet.Change";
    public const string DeviceRead = "Device.Read";
    public const string DeviceDebug = "Device.Debug";
    public const string DeviceControl = "Device.Control";
    public const string DeviceConfigure = "Device.Configure";
    public const string CalibrationRead = "Calibration.Read";
    public const string CalibrationEdit = "Calibration.Edit";
    public const string AlarmRead = "Alarm.Read";
    public const string AlarmAcknowledge = "Alarm.Acknowledge";
    public const string AlarmReset = "Alarm.Reset";
    public const string TraceRead = "Trace.Read";
    public const string TraceExport = "Trace.Export";
    public const string AuditRead = "Audit.Read";
    public const string UserManage = "User.Manage";
    public const string RoleManage = "Role.Manage";
    public const string SystemConfigure = "System.Configure";
    public const string SystemRead = "System.Read";
    public const string CapabilityActivate = "Capability.Activate";
    public const string BackupCreate = "Backup.Create";
    public const string BackupRestore = "Backup.Restore";
    public const string UpgradeInstall = "Upgrade.Install";
    public const string UpgradeRollback = "Upgrade.Rollback";
    public const string RecoveryResolve = "Recovery.Resolve";
    public const string BatchRead = "Batch.Read";
    public const string InspectionRead = "Inspection.Read";
    public const string BatchEdit = "Batch.Edit";
    public const string ReportRead = "Report.Read";
    public const string ReportExport = "Report.Export";

    public static IReadOnlyList<string> All { get; } =
    [
        ProductionRead, ProductionControl,
        MaterialRead, MaterialEdit,
        BomRead, BomEdit,
        RecipeRead, RecipeEdit, RecipePublish,
        PalletRead, PalletChange,
        DeviceRead, DeviceDebug, DeviceControl, DeviceConfigure,
        CalibrationRead, CalibrationEdit,
        AlarmRead, AlarmAcknowledge, AlarmReset,
        TraceRead, TraceExport, AuditRead,
        UserManage, RoleManage, SystemConfigure, SystemRead,
        CapabilityActivate, BackupCreate, BackupRestore,
        UpgradeInstall, UpgradeRollback, RecoveryResolve,
        BatchRead, BatchEdit,
        InspectionRead,
        ReportRead, ReportExport,
    ];
}
