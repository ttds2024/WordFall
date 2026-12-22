# WordFall server benchmarks

This project contains standalone BenchmarkDotNet microbenchmarks for the .NET 10 server. It references the real server project and uses the repository's English and Russian word lists.

## Run

From the repository root, execute:

    dotnet run -c Release --project server/WordFall.Server.Benchmarks -- --filter '*'

Run one group:

    dotnet run -c Release --project server/WordFall.Server.Benchmarks -- --filter '*Tile*'
    dotnet run -c Release --project server/WordFall.Server.Benchmarks -- --filter '*WordList*'
    dotnet run -c Release --project server/WordFall.Server.Benchmarks -- --filter '*MatchState*'
    dotnet run -c Release --project server/WordFall.Server.Benchmarks -- --filter '*ProtocolJson*'

BenchmarkDotNet builds and runs optimized benchmark executables. Use a Release configuration and avoid running other CPU-intensive workloads at the same time. The first run includes restore/build and JIT warm-up; compare steady-state measurements, not total command duration.

## Included scenarios

- **Tile generation** — deterministic Tiles.Spec / Tiles.Letter for English and Russian, including magic-hat letter changes and batches of 100–10,000 tiles.
- **Word lists** — parse the real words_en.txt / words_ru.txt assets and measure successful lookups, misses, and normalization.
- **Match state** — accept a valid word and reject a letter-mismatched word, including tile validation, dictionary lookup, scoring, and claim handling.
- **Protocol JSON** — deserialize a representative client word frame and serialize a server claimed message to UTF-8 bytes.

These are in-process CPU/allocation benchmarks. They deliberately do not measure PostgreSQL latency, WebSocket network throughput, or multi-client contention. Use the existing integration/load tests for those end-to-end characteristics.

Results are written to BenchmarkDotNet.Artifacts/ in the current working directory and should not be committed.
