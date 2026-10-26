namespace Domec.DPS.Domain.Production;

/// <summary>
/// 二维码载荷解析策略接口。
/// 允许针对不同设备（如 CAM-01、手持扫码枪）、厂商标准与码制定义专属解析算子。
/// </summary>
public interface IQrCodePayloadStrategy
{
    /// <summary>
    /// 策略执行优先级（升序排序，数值越小越优先执行）。
    /// 标准前缀正则策略通常为 100，多分隔符策略为 200，保底策略为 1000。
    /// </summary>
    int Order { get; }

    /// <summary>
    /// 快速探测当前策略是否能够处理该原始扫码文本。
    /// </summary>
    /// <param name="rawText">待解析的扫码原始字符串。</param>
    /// <returns>若符合该策略的格式特征则返回 true。</returns>
    bool CanHandle(string rawText);

    /// <summary>
    /// 解析原始扫码文本为结构化 QrCodePayload 对象。
    /// </summary>
    /// <param name="rawText">待解析的扫码原始字符串。</param>
    /// <returns>标准化载荷结构。</returns>
    QrCodePayload Parse(string rawText);
}
