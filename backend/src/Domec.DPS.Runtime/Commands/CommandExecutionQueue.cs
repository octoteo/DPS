using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Runtime.Commands;

internal sealed class CommandExecutionQueue
{
    private readonly Channel<Guid> _channel;

    public CommandExecutionQueue(IOptions<RuntimeOptions> options)
    {
        _channel = Channel.CreateBounded<Guid>(new BoundedChannelOptions(options.Value.ExecutionQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = true,
            AllowSynchronousContinuations = false,
        });
    }

    public ChannelReader<Guid> Reader => _channel.Reader;

    public ValueTask WriteAsync(Guid commandId, CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(commandId, cancellationToken);
}
