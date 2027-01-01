using BenchmarkDotNet.Running;

#if DEBUG
BenchmarkRunner.Run<Benchmarks.Benchmarks>(new BenchmarkDotNet.Configs.DebugInProcessConfig(), args);
#else
BenchmarkRunner.Run<Benchmarks.Benchmarks>(args: args);
#endif