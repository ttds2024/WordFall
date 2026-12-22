using BenchmarkDotNet.Running;
using WordFall.Server.Benchmarks;

BenchmarkSwitcher.FromAssembly(typeof(TileGenerationBenchmarks).Assembly).Run(args);
