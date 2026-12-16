using System.Text.Json.Nodes;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Contracts.Calibration;
using Domec.DPS.Contracts.Capabilities;
using Domec.DPS.Contracts.Materials;
using Domec.DPS.Contracts.Pallets;
using Domec.DPS.Contracts.Production;
using Domec.DPS.Contracts.Recipes;
using Domec.DPS.Contracts.System;
using Domec.DPS.Contracts.Devices;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Domec.DPS.Server.OpenApi;

internal sealed class CommandPayloadDocumentTransformer : IOpenApiDocumentTransformer
{
    public async Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        var materialSavePayload = await context.GetOrCreateSchemaAsync(
            typeof(MaterialSavePayload),
            parameterDescription: null,
            cancellationToken).ConfigureAwait(false);
        var materialDeletePayload = await context.GetOrCreateSchemaAsync(
            typeof(MaterialDeletePayload),
            parameterDescription: null,
            cancellationToken).ConfigureAwait(false);
        var palletSavePayload = await context.GetOrCreateSchemaAsync(
            typeof(PalletSavePayload),
            parameterDescription: null,
            cancellationToken).ConfigureAwait(false);
        var palletDeletePayload = await context.GetOrCreateSchemaAsync(
            typeof(PalletDeletePayload),
            parameterDescription: null,
            cancellationToken).ConfigureAwait(false);
        var capabilitySaveDraftPayload = await context.GetOrCreateSchemaAsync(
            typeof(CapabilitySaveDraftPayload), null, cancellationToken).ConfigureAwait(false);
        var capabilityActivatePayload = await context.GetOrCreateSchemaAsync(
            typeof(CapabilityActivatePayload), null, cancellationToken).ConfigureAwait(false);
        var deviceLedgerSavePayload = await context.GetOrCreateSchemaAsync(
            typeof(DeviceLedgerSaveIntent), null, cancellationToken).ConfigureAwait(false);
        var deviceLedgerActivatePayload = await context.GetOrCreateSchemaAsync(
            typeof(DeviceLedgerActivateIntent), null, cancellationToken).ConfigureAwait(false);
        var recipeSaveDraftPayload = await context.GetOrCreateSchemaAsync(
            typeof(RecipeSaveDraftPayload), null, cancellationToken).ConfigureAwait(false);
        var recipeCreateRevisionPayload = await context.GetOrCreateSchemaAsync(
            typeof(RecipeCreateRevisionPayload), null, cancellationToken).ConfigureAwait(false);
        var recipePublishPayload = await context.GetOrCreateSchemaAsync(
            typeof(RecipePublishPayload), null, cancellationToken).ConfigureAwait(false);
        var stationConfigPayload = await context.GetOrCreateSchemaAsync(
            typeof(StationConfigPayload), null, cancellationToken).ConfigureAwait(false);
        var stationSetPalletPresencePayload = await context.GetOrCreateSchemaAsync(
            typeof(StationSetPalletPresencePayload), null, cancellationToken).ConfigureAwait(false);
        var palletStartCyclePayload = await context.GetOrCreateSchemaAsync(
            typeof(PalletStartCyclePayload), null, cancellationToken).ConfigureAwait(false);
        var palletRequestClearPayload = await context.GetOrCreateSchemaAsync(
            typeof(PalletRequestClearPayload), null, cancellationToken).ConfigureAwait(false);
        var palletConfirmClearedPayload = await context.GetOrCreateSchemaAsync(
            typeof(PalletConfirmClearedPayload), null, cancellationToken).ConfigureAwait(false);
        var palletUpdateOrderPayload = await context.GetOrCreateSchemaAsync(
            typeof(PalletUpdateOrderPayload), null, cancellationToken).ConfigureAwait(false);
        var palletDeleteOrderPayload = await context.GetOrCreateSchemaAsync(
            typeof(PalletDeleteOrderPayload), null, cancellationToken).ConfigureAwait(false);
        var palletBatchDeleteOrdersPayload = await context.GetOrCreateSchemaAsync(
            typeof(PalletBatchDeleteOrdersPayload), null, cancellationToken).ConfigureAwait(false);
        var recollectPickArrivalPayload = await context.GetOrCreateSchemaAsync(
            typeof(RecollectPickArrivalPayload), null, cancellationToken).ConfigureAwait(false);
        var userDisablePayload = await context.GetOrCreateSchemaAsync(
            typeof(UserDisablePayload), null, cancellationToken).ConfigureAwait(false);
        var alarmAcknowledgePayload = await context.GetOrCreateSchemaAsync(
            typeof(AlarmAcknowledgePayload), null, cancellationToken).ConfigureAwait(false);
        var alarmResetPayload = await context.GetOrCreateSchemaAsync(
            typeof(AlarmResetPayload), null, cancellationToken).ConfigureAwait(false);
        var userResetPasswordPayload = await context.GetOrCreateSchemaAsync(
            typeof(UserResetPasswordPayload), null, cancellationToken).ConfigureAwait(false);
        var roleSavePermissionsPayload = await context.GetOrCreateSchemaAsync(
            typeof(RoleSavePermissionsPayload), null, cancellationToken).ConfigureAwait(false);
        var userCreatePayload = await context.GetOrCreateSchemaAsync(
            typeof(UserCreatePayload), null, cancellationToken).ConfigureAwait(false);
        var userAssignRolesPayload = await context.GetOrCreateSchemaAsync(
            typeof(UserAssignRolesPayload), null, cancellationToken).ConfigureAwait(false);
        var roleCreatePayload = await context.GetOrCreateSchemaAsync(
            typeof(RoleCreatePayload), null, cancellationToken).ConfigureAwait(false);
        var systemConfigSavePayload = await context.GetOrCreateSchemaAsync(
            typeof(SystemConfigSavePayload), null, cancellationToken).ConfigureAwait(false);
        var systemConfigDeletePayload = await context.GetOrCreateSchemaAsync(
            typeof(SystemConfigDeletePayload), null, cancellationToken).ConfigureAwait(false);
        var dictTypeSavePayload = await context.GetOrCreateSchemaAsync(
            typeof(DictTypeSavePayload), null, cancellationToken).ConfigureAwait(false);
        var dictTypeDeletePayload = await context.GetOrCreateSchemaAsync(
            typeof(DictTypeDeletePayload), null, cancellationToken).ConfigureAwait(false);
        var dictDataSavePayload = await context.GetOrCreateSchemaAsync(
            typeof(DictDataSavePayload), null, cancellationToken).ConfigureAwait(false);
        var dictDataDeletePayload = await context.GetOrCreateSchemaAsync(
            typeof(DictDataDeletePayload), null, cancellationToken).ConfigureAwait(false);
        var calibrationSavePayload = await context.GetOrCreateSchemaAsync(
            typeof(CalibrationSavePayload), null, cancellationToken).ConfigureAwait(false);
        var deviceStartJogPayload = await context.GetOrCreateSchemaAsync(
            typeof(DeviceStartJogPayload), null, cancellationToken).ConfigureAwait(false);
        var deviceStopJogPayload = await context.GetOrCreateSchemaAsync(
            typeof(DeviceStopJogPayload), null, cancellationToken).ConfigureAwait(false);
        var deviceSetSuctionPayload = await context.GetOrCreateSchemaAsync(
            typeof(DeviceSetSuctionPayload), null, cancellationToken).ConfigureAwait(false);
        var deviceManualPositionPayload = await context.GetOrCreateSchemaAsync(
            typeof(DeviceManualPositionPayload), null, cancellationToken).ConfigureAwait(false);
        var deviceHomePayload = await context.GetOrCreateSchemaAsync(
            typeof(DeviceHomePayload), null, cancellationToken).ConfigureAwait(false);
        var deviceParkPayload = await context.GetOrCreateSchemaAsync(
            typeof(DeviceParkPayload), null, cancellationToken).ConfigureAwait(false);
        var deviceCalibratePayload = await context.GetOrCreateSchemaAsync(
            typeof(DeviceCalibratePayload), null, cancellationToken).ConfigureAwait(false);
        var deviceAcknowledgePlcDialogPayload = await context.GetOrCreateSchemaAsync(
            typeof(DeviceAcknowledgePlcDialogPayload), null, cancellationToken).ConfigureAwait(false);
        var labelBindMaterialPayload = await context.GetOrCreateSchemaAsync(
            typeof(LabelBindMaterialPayload), null, cancellationToken).ConfigureAwait(false);
        var labelCreatePayload = await context.GetOrCreateSchemaAsync(
            typeof(LabelCreatePayload), null, cancellationToken).ConfigureAwait(false);
        var labelRemovePayload = await context.GetOrCreateSchemaAsync(
            typeof(LabelRemovePayload), null, cancellationToken).ConfigureAwait(false);
        var labelBatchRemovePayload = await context.GetOrCreateSchemaAsync(
            typeof(LabelBatchRemovePayload), null, cancellationToken).ConfigureAwait(false);
        var labelUpdatePayload = await context.GetOrCreateSchemaAsync(
            typeof(LabelUpdatePayload), null, cancellationToken).ConfigureAwait(false);
        var labelBatchImportPayload = await context.GetOrCreateSchemaAsync(
            typeof(LabelBatchImportPayload), null, cancellationToken).ConfigureAwait(false);
        var labelSyncFromMesPayload = await context.GetOrCreateSchemaAsync(
            typeof(LabelSyncFromMesPayload), null, cancellationToken).ConfigureAwait(false);
        var bomCreateHeaderPayload = await context.GetOrCreateSchemaAsync(
            typeof(BomCreateHeaderPayload), null, cancellationToken).ConfigureAwait(false);
        var bomUpdateHeaderPayload = await context.GetOrCreateSchemaAsync(
            typeof(BomUpdateHeaderPayload), null, cancellationToken).ConfigureAwait(false);
        var bomDeleteHeaderPayload = await context.GetOrCreateSchemaAsync(
            typeof(BomDeleteHeaderPayload), null, cancellationToken).ConfigureAwait(false);
        var bomBatchDeleteHeadersPayload = await context.GetOrCreateSchemaAsync(
            typeof(BomBatchDeleteHeadersPayload), null, cancellationToken).ConfigureAwait(false);
        var bomAddItemPayload = await context.GetOrCreateSchemaAsync(
            typeof(BomAddItemPayload), null, cancellationToken).ConfigureAwait(false);
        var bomUpdateItemPayload = await context.GetOrCreateSchemaAsync(
            typeof(BomUpdateItemPayload), null, cancellationToken).ConfigureAwait(false);
        var bomRemoveItemPayload = await context.GetOrCreateSchemaAsync(
            typeof(BomRemoveItemPayload), null, cancellationToken).ConfigureAwait(false);
        var bomBatchRemoveItemsPayload = await context.GetOrCreateSchemaAsync(
            typeof(BomBatchRemoveItemsPayload), null, cancellationToken).ConfigureAwait(false);
        var bomBatchImportPayload = await context.GetOrCreateSchemaAsync(
            typeof(BomBatchImportPayload), null, cancellationToken).ConfigureAwait(false);
        document.Components ??= new OpenApiComponents();
        document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
        document.Components.Schemas["BomCreateHeaderPayload"] = bomCreateHeaderPayload;
        document.Components.Schemas["BomUpdateHeaderPayload"] = bomUpdateHeaderPayload;
        document.Components.Schemas["BomDeleteHeaderPayload"] = bomDeleteHeaderPayload;
        document.Components.Schemas["BomBatchDeleteHeadersPayload"] = bomBatchDeleteHeadersPayload;
        document.Components.Schemas["BomAddItemPayload"] = bomAddItemPayload;
        document.Components.Schemas["BomUpdateItemPayload"] = bomUpdateItemPayload;
        document.Components.Schemas["BomRemoveItemPayload"] = bomRemoveItemPayload;
        document.Components.Schemas["BomBatchRemoveItemsPayload"] = bomBatchRemoveItemsPayload;
        document.Components.Schemas["BomBatchImportPayload"] = bomBatchImportPayload;
        document.Components.Schemas["LabelBindMaterialPayload"] = labelBindMaterialPayload;
        document.Components.Schemas["LabelCreatePayload"] = labelCreatePayload;
        document.Components.Schemas["LabelRemovePayload"] = labelRemovePayload;
        document.Components.Schemas["LabelBatchRemovePayload"] = labelBatchRemovePayload;
        document.Components.Schemas["LabelUpdatePayload"] = labelUpdatePayload;
        document.Components.Schemas["LabelBatchImportPayload"] = labelBatchImportPayload;
        document.Components.Schemas["LabelSyncFromMesPayload"] = labelSyncFromMesPayload;
        document.Components.Schemas["MaterialSavePayload"] = materialSavePayload;
        document.Components.Schemas["MaterialDeletePayload"] = materialDeletePayload;
        document.Components.Schemas["PalletSavePayload"] = palletSavePayload;
        document.Components.Schemas["PalletDeletePayload"] = palletDeletePayload;
        document.Components.Schemas["CapabilitySaveDraftPayload"] = capabilitySaveDraftPayload;
        document.Components.Schemas["CapabilityActivatePayload"] = capabilityActivatePayload;
        document.Components.Schemas["DeviceLedgerSavePayload"] = deviceLedgerSavePayload;
        document.Components.Schemas["DeviceLedgerActivatePayload"] = deviceLedgerActivatePayload;
        document.Components.Schemas["RecipeSaveDraftPayload"] = recipeSaveDraftPayload;
        document.Components.Schemas["RecipeCreateRevisionPayload"] = recipeCreateRevisionPayload;
        document.Components.Schemas["RecipePublishPayload"] = recipePublishPayload;
        document.Components.Schemas["StationConfigPayload"] = stationConfigPayload;
        document.Components.Schemas["StationSetPalletPresencePayload"] = stationSetPalletPresencePayload;
        document.Components.Schemas["PalletStartCyclePayload"] = palletStartCyclePayload;
        document.Components.Schemas["PalletRequestClearPayload"] = palletRequestClearPayload;
        document.Components.Schemas["PalletConfirmClearedPayload"] = palletConfirmClearedPayload;
        document.Components.Schemas["PalletUpdateOrderPayload"] = palletUpdateOrderPayload;
        document.Components.Schemas["PalletDeleteOrderPayload"] = palletDeleteOrderPayload;
        document.Components.Schemas["PalletBatchDeleteOrdersPayload"] = palletBatchDeleteOrdersPayload;
        document.Components.Schemas["RecollectPickArrivalPayload"] = recollectPickArrivalPayload;
        document.Components.Schemas["UserDisablePayload"] = userDisablePayload;
        document.Components.Schemas["AlarmAcknowledgePayload"] = alarmAcknowledgePayload;
        document.Components.Schemas["AlarmResetPayload"] = alarmResetPayload;
        document.Components.Schemas["UserResetPasswordPayload"] = userResetPasswordPayload;
        document.Components.Schemas["RoleSavePermissionsPayload"] = roleSavePermissionsPayload;
        document.Components.Schemas["UserCreatePayload"] = userCreatePayload;
        document.Components.Schemas["UserAssignRolesPayload"] = userAssignRolesPayload;
        document.Components.Schemas["RoleCreatePayload"] = roleCreatePayload;
        document.Components.Schemas["SystemConfigSavePayload"] = systemConfigSavePayload;
        document.Components.Schemas["SystemConfigDeletePayload"] = systemConfigDeletePayload;
        document.Components.Schemas["DictTypeSavePayload"] = dictTypeSavePayload;
        document.Components.Schemas["DictTypeDeletePayload"] = dictTypeDeletePayload;
        document.Components.Schemas["DictDataSavePayload"] = dictDataSavePayload;
        document.Components.Schemas["DictDataDeletePayload"] = dictDataDeletePayload;
        document.Components.Schemas["CalibrationSavePayload"] = calibrationSavePayload;
        document.Components.Schemas["DeviceStartJogPayload"] = deviceStartJogPayload;
        document.Components.Schemas["DeviceStopJogPayload"] = deviceStopJogPayload;
        document.Components.Schemas["DeviceSetSuctionPayload"] = deviceSetSuctionPayload;
        document.Components.Schemas["DeviceManualPositionPayload"] = deviceManualPositionPayload;
        document.Components.Schemas["DeviceHomePayload"] = deviceHomePayload;
        document.Components.Schemas["DeviceParkPayload"] = deviceParkPayload;
        document.Components.Schemas["DeviceCalibratePayload"] = deviceCalibratePayload;
        document.Components.Schemas["DeviceAcknowledgePlcDialogPayload"] = deviceAcknowledgePlcDialogPayload;
        document.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        document.Extensions["x-dps-command-payloads"] = new JsonNodeExtension(new JsonObject
        {
            [CommandTypes.MaterialSave] = "#/components/schemas/MaterialSavePayload",
            [CommandTypes.MaterialDelete] = "#/components/schemas/MaterialDeletePayload",
            [CommandTypes.PalletSave] = "#/components/schemas/PalletSavePayload",
            [CommandTypes.PalletDelete] = "#/components/schemas/PalletDeletePayload",
            [CommandTypes.CapabilitySaveDraft] = "#/components/schemas/CapabilitySaveDraftPayload",
            [CommandTypes.CapabilityActivate] = "#/components/schemas/CapabilityActivatePayload",
            [CommandTypes.DeviceLedgerSave] = "#/components/schemas/DeviceLedgerSavePayload",
            [CommandTypes.DeviceLedgerActivate] = "#/components/schemas/DeviceLedgerActivatePayload",
            [CommandTypes.RecipeSaveDraft] = "#/components/schemas/RecipeSaveDraftPayload",
            [CommandTypes.RecipeCreateRevision] = "#/components/schemas/RecipeCreateRevisionPayload",
            [CommandTypes.RecipePublish] = "#/components/schemas/RecipePublishPayload",
            [CommandTypes.StationRegister] = "#/components/schemas/StationConfigPayload",
            [CommandTypes.StationUpdateConfig] = "#/components/schemas/StationConfigPayload",
            [CommandTypes.StationSetPalletPresence] = "#/components/schemas/StationSetPalletPresencePayload",
            [CommandTypes.PalletStartCycle] = "#/components/schemas/PalletStartCyclePayload",
            [CommandTypes.PalletRequestClear] = "#/components/schemas/PalletRequestClearPayload",
            [CommandTypes.PalletConfirmCleared] = "#/components/schemas/PalletConfirmClearedPayload",
            [CommandTypes.PalletUpdateOrder] = "#/components/schemas/PalletUpdateOrderPayload",
            [CommandTypes.PalletDeleteOrder] = "#/components/schemas/PalletDeleteOrderPayload",
            [CommandTypes.PalletBatchDeleteOrders] = "#/components/schemas/PalletBatchDeleteOrdersPayload",
            [CommandTypes.InspectionRecollectPickArrival] = "#/components/schemas/RecollectPickArrivalPayload",
            [CommandTypes.UserDisable] = "#/components/schemas/UserDisablePayload",
            [CommandTypes.AlarmAcknowledge] = "#/components/schemas/AlarmAcknowledgePayload",
            [CommandTypes.AlarmReset] = "#/components/schemas/AlarmResetPayload",
            [CommandTypes.UserResetPassword] = "#/components/schemas/UserResetPasswordPayload",
            [CommandTypes.RoleSavePermissions] = "#/components/schemas/RoleSavePermissionsPayload",
            [CommandTypes.UserCreate] = "#/components/schemas/UserCreatePayload",
            [CommandTypes.UserAssignRoles] = "#/components/schemas/UserAssignRolesPayload",
            [CommandTypes.RoleCreate] = "#/components/schemas/RoleCreatePayload",
            [CommandTypes.SystemConfigSave] = "#/components/schemas/SystemConfigSavePayload",
            [CommandTypes.SystemConfigDelete] = "#/components/schemas/SystemConfigDeletePayload",
            [CommandTypes.DictTypeSave] = "#/components/schemas/DictTypeSavePayload",
            [CommandTypes.DictTypeDelete] = "#/components/schemas/DictTypeDeletePayload",
            [CommandTypes.DictDataSave] = "#/components/schemas/DictDataSavePayload",
            [CommandTypes.DictDataDelete] = "#/components/schemas/DictDataDeletePayload",
            [CommandTypes.CalibrationSave] = "#/components/schemas/CalibrationSavePayload",
            [CommandTypes.DeviceStartJog] = "#/components/schemas/DeviceStartJogPayload",
            [CommandTypes.DeviceStopJog] = "#/components/schemas/DeviceStopJogPayload",
            [CommandTypes.DeviceSetSuction] = "#/components/schemas/DeviceSetSuctionPayload",
            [CommandTypes.DeviceManualPosition] = "#/components/schemas/DeviceManualPositionPayload",
            [CommandTypes.DeviceHome] = "#/components/schemas/DeviceHomePayload",
            [CommandTypes.DevicePark] = "#/components/schemas/DeviceParkPayload",
            [CommandTypes.DeviceCalibrate] = "#/components/schemas/DeviceCalibratePayload",
            [CommandTypes.DeviceAcknowledgePlcDialog] = "#/components/schemas/DeviceAcknowledgePlcDialogPayload",
            [CommandTypes.LabelBindMaterial] = "#/components/schemas/LabelBindMaterialPayload",
            [CommandTypes.LabelCreate] = "#/components/schemas/LabelCreatePayload",
            [CommandTypes.LabelRemove] = "#/components/schemas/LabelRemovePayload",
            [CommandTypes.LabelBatchRemove] = "#/components/schemas/LabelBatchRemovePayload",
            [CommandTypes.LabelUpdate] = "#/components/schemas/LabelUpdatePayload",
            [CommandTypes.LabelBatchImport] = "#/components/schemas/LabelBatchImportPayload",
            [CommandTypes.LabelSyncFromMes] = "#/components/schemas/LabelSyncFromMesPayload",
            [CommandTypes.BomCreateHeader] = "#/components/schemas/BomCreateHeaderPayload",
            [CommandTypes.BomUpdateHeader] = "#/components/schemas/BomUpdateHeaderPayload",
            [CommandTypes.BomDeleteHeader] = "#/components/schemas/BomDeleteHeaderPayload",
            [CommandTypes.BomBatchDeleteHeaders] = "#/components/schemas/BomBatchDeleteHeadersPayload",
            [CommandTypes.BomAddItem] = "#/components/schemas/BomAddItemPayload",
            [CommandTypes.BomUpdateItem] = "#/components/schemas/BomUpdateItemPayload",
            [CommandTypes.BomRemoveItem] = "#/components/schemas/BomRemoveItemPayload",
            [CommandTypes.BomBatchRemoveItems] = "#/components/schemas/BomBatchRemoveItemsPayload",
            [CommandTypes.BomBatchImport] = "#/components/schemas/BomBatchImportPayload",
        });
    }
}
