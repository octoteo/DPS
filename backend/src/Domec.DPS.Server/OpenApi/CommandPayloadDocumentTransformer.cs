using System.Text.Json.Nodes;
using Domec.DPS.Application.Commands;
using Domec.DPS.Contracts.Materials;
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
        document.Components ??= new OpenApiComponents();
        document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
        document.Components.Schemas["MaterialSavePayload"] = materialSavePayload;
        document.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        document.Extensions["x-dps-command-payloads"] = new JsonNodeExtension(new JsonObject
        {
            [CommandTypes.MaterialSave] = "#/components/schemas/MaterialSavePayload",
        });
    }
}
