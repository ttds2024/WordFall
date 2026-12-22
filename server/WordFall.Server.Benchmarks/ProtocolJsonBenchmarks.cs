using System.Text;
using BenchmarkDotNet.Attributes;
using WordFall.Server;

namespace WordFall.Server.Benchmarks;

[MemoryDiagnoser]
public class ProtocolJsonBenchmarks
{
    private static readonly byte[] ClientWordFrame = Encoding.UTF8.GetBytes(
        """{"type":"word","lang":"en","id":42,"tiles":[11,12,13],"word":"cat"}""");

    private static readonly ClaimedMessage ServerWordMessage = new(
        "you",
        42,
        "cat",
        new[] { 11, 12, 13 },
        600,
        300,
        1_200,
        900,
        4);

    [Benchmark(Baseline = true)]
    public ClientMessage? DeserializeClientFrame() => Json.Read(ClientWordFrame);

    [Benchmark]
    public byte[] SerializeServerFrame() => Json.WriteUtf8(ServerWordMessage);
}
