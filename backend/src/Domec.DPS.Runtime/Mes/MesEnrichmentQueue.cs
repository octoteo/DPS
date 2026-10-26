using System.Threading.Channels;

namespace Domec.DPS.Runtime.Mes;

/// <summary>
/// MES 异步富化队列项。
/// </summary>
public sealed record MesEnrichmentItem(
    string Barcode,
    decimal? GrossWeightKg,
    decimal? NetWeightKg,
    long QrReqSeq);

/// <summary>
/// MES 异步富化队列契约。
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Queue abstraction based on bounded System.Threading.Channels")]
public interface IMesEnrichmentQueue
{
    bool TryEnqueue(MesEnrichmentItem item);
    ValueTask<MesEnrichmentItem> DequeueAsync(CancellationToken cancellationToken);
}

/// <summary>
/// 基于内存有界通道（BoundedChannel）的 MES 异步富化队列实现。
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Queue abstraction based on bounded System.Threading.Channels")]
internal sealed class MesEnrichmentQueue : IMesEnrichmentQueue
{
    private readonly Channel<MesEnrichmentItem> _channel = Channel.CreateBounded<MesEnrichmentItem>(
        new BoundedChannelOptions(1024)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleWriter = false,
            SingleReader = true,
        });

    public bool TryEnqueue(MesEnrichmentItem item) => _channel.Writer.TryWrite(item);

    public ValueTask<MesEnrichmentItem> DequeueAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAsync(cancellationToken);
}
