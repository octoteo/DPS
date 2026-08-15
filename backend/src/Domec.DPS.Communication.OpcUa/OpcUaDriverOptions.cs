namespace Domec.DPS.Communication.OpcUa;

/// <summary>
/// OpcUaDriver 全局选项（由 AddDpsOpcUaDriver 注册，可被 IConfiguration 绑定）。
/// TODO_SITE_CONFIRMATION：PkiRootPath 默认值未经现场签署，仅适用于开发/测试环境；
/// 生产部署必须显式配置到现场批准的证书存储位置（文档 #46：保护客户端私钥、固定证书目录）。
/// </summary>
public sealed class OpcUaDriverOptions
{
    /// <summary>客户端应用名（写入 ApplicationConfiguration 与会话名）。</summary>
    public string ApplicationName { get; set; } = "Domec.DPS.Client";

    /// <summary>
    /// PKI 根目录（own/trusted/issuers/rejected 四个证书存储的父目录）。
    /// 连接级可用 ExtraOptions["certificateStorePath"] 覆盖（每设备可隔离）。
    /// TODO_SITE_CONFIRMATION：默认指向用户本地数据目录，生产必须改为现场签署路径。
    /// </summary>
    public string PkiRootPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Domec", "DPS", "opcua-pki");

    /// <summary>客户端应用证书 SubjectName（自签证书不存在时按此创建）。</summary>
    public string ClientCertificateSubjectName { get; set; } = "CN=Domec.DPS.Client, O=Domec";

    /// <summary>客户端应用证书 StoreType（Directory/PEM 等待现场统一）。</summary>
    public string CertificateStoreType { get; set; } = "Directory";
}
