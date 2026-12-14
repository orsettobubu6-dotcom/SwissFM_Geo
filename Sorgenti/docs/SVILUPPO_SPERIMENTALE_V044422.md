# v0.4.44.22 DEV — Native qualification preparation

No change to the operational schema, acquisition defaults, algorithms, or formal roadmap. The release gate is unchanged. This is preparation for native execution, not native qualification.

## Evidence
`python -B -I tools/dev_parallel.py --out <new-empty-folder-outside-source> --workers 4 --timeout 180`

The runner stores each suite's original log and result JSON (exit code, status, log SHA-256) immediately after completion, then atomically replaces the progressive summary. `complete=false` is never a pass. If a coordinator is interrupted, inspect the individual `.result.json` records and the partial summary; do not infer missing exits. Fresh directories prevent accidental reuse; an exclusive marker prevents cooperating runs sharing a directory. Known unittest skip summaries are classified as incomplete, not passed. This is not a signed/tamper-proof evidence store, nor a guarantee of persistence after physical power loss. The runner does not prove the absence of every possible unreported skip in arbitrary scripts.

## Native tests
The manual workflow `native-stability-dev.yml` builds Release with analyzers, explicitly builds ExperimentalChecks (not in the solution), runs experimental and contract checks, builds the web frontend, publishes the Collector and runs platform-specific smoke tests. Linux additionally runs the existing real MQTT/HTTP Collector test using its legacy configuration. The strict skip inventory fails on critical skips. A missing trusted GeoPackage is not a pass; provide the verified dataset only on an authorized runner. The workflow uploads logs even when a step fails. It does not publish releases or qualify G00. The source manifest must match the checkout byte for byte (use the exact distributed tree, not an arbitrary branch). See the original build-net10.yml qualification workflow for full G00.

Five new C# checks exercise the actual batch ingestion service: successful commit, fault injection at second receipt, retry, pre-cancellation, invalid later row and unmatched receipt (retry is part of the fault-injection check). Uses temporary synthetic databases. No native execution or compilation claim. A local variable name collision in ExperimentalChecks was removed (static review only).

## Remaining P0
Actual .NET 10 build and tests, real durable-mode MQTT/HTTP integration with Geo, browser end-to-end, trusted GeoPackage, full Windows/Linux evidence, soak over 24 hours and formal approval. The current Python SQLite engine is below the application's required version; Python tests do not qualify native SQLite.
