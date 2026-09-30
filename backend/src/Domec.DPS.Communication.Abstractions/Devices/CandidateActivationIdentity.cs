namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 设备激活候选与结果的完整身份元组。
/// 必须由执行器、仓储、候选加载器与运行图 Host 全程携带，严禁仅凭 Revision 判定。
/// </summary>
public sealed record CandidateActivationIdentity(
    string DeviceId,
    string ActivationId,
    int CandidateRevision,
    string ConfigurationSha256);
