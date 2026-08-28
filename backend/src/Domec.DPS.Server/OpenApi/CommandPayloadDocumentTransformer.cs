using System.Text.Json.Nodes;
using Domec.DPS.Application.Commands;
using Domec.DPS.Application.Devices;
using Domec.DPS.Contracts.Capabilities;
using Domec.DPS.Contracts.Materials;
using Domec.DPS.Contracts.Recipes;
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
        document.Components ??= new OpenApiComponents();
        document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
        document.Components.Schemas["MaterialSavePayload"] = materialSavePayload;
        document.Components.Schemas["CapabilitySaveDraftPayload"] = capabilitySaveDraftPayload;
        document.Components.Schemas["CapabilityActivatePayload"] = capabilityActivatePayload;
        document.Components.Schemas["DeviceLedgerSavePayload"] = deviceLedgerSavePayload;
        document.Components.Schemas["DeviceLedgerActivatePayload"] = deviceLedgerActivatePayload;
        document.Components.Schemas["RecipeSaveDraftPayload"] = recipeSaveDraftPayload;
        document.Components.Schemas["RecipeCreateRevisionPayload"] = recipeCreateRevisionPayload;
        document.Components.Schemas["RecipePublishPayload"] = recipePublishPayload;
        document.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        document.Extensions["x-dps-command-payloads"] = new JsonNodeExtension(new JsonObject
        {
            [CommandTypes.MaterialSave] = "#/components/schemas/MaterialSavePayload",
            [CommandTypes.CapabilitySaveDraft] = "#/components/schemas/CapabilitySaveDraftPayload",
            [CommandTypes.CapabilityActivate] = "#/components/schemas/CapabilityActivatePayload",
            [CommandTypes.DeviceLedgerSave] = "#/components/schemas/DeviceLedgerSavePayload",
            [CommandTypes.DeviceLedgerActivate] = "#/components/schemas/DeviceLedgerActivatePayload",
            [CommandTypes.RecipeSaveDraft] = "#/components/schemas/RecipeSaveDraftPayload",
            [CommandTypes.RecipeCreateRevision] = "#/components/schemas/RecipeCreateRevisionPayload",
            [CommandTypes.RecipePublish] = "#/components/schemas/RecipePublishPayload",
        });
    }
}
