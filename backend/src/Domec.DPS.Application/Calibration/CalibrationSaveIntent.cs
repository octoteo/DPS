using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Domain.Production;

namespace Domec.DPS.Application.Calibration;

public sealed class CalibrationTargetTypeJsonConverter : JsonConverter<CalibrationTargetType>
{
    public override CalibrationTargetType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var intVal))
        {
            return (CalibrationTargetType)intVal;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var str = reader.GetString();
            if (string.Equals(str, "Station", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(str, "PalletStation", StringComparison.OrdinalIgnoreCase))
            {
                return CalibrationTargetType.PalletStation;
            }
            if (string.Equals(str, "PickPoint", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(str, "PickBaseline", StringComparison.OrdinalIgnoreCase))
            {
                return CalibrationTargetType.PickBaseline;
            }
        }

        throw new JsonException($"Unable to convert to CalibrationTargetType.");
    }

    public override void Write(Utf8JsonWriter writer, CalibrationTargetType value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value == CalibrationTargetType.PalletStation ? "Station" : "PickPoint");
    }
}

public sealed record CalibrationSaveIntent(
    [property: JsonConverter(typeof(CalibrationTargetTypeJsonConverter))]
    CalibrationTargetType TargetType,
    string TargetId,
    decimal X,
    decimal Y,
    decimal Z,
    decimal R,
    string? Notes = null,
    // 抓取位坐标基准语义；缺省保持历史示教点，不影响既有工位标定。
    // 可空：客户端未提交该字段时保持历史示教点语义，避免反序列化拒绝。
    PickFrameKind? FrameKind = null,
    decimal? InwardUDeg = null,
    decimal? InwardVDeg = null,
    decimal? ApproachRDeg = null,
    bool? EntrySwapLengthWidth = null);
