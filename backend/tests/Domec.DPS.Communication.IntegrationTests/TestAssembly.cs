using Xunit;

// 三协议集成测试共用本机端口与 OPC UA PKI：与 Server/Persistence 集成测试一致，禁用程序集内并行。
[assembly: CollectionBehavior(DisableTestParallelization = true)]
