# v0.4.44.23 DEV — Durable MQTT native qualification harness (not RC)

No new operational features, schema changes, or formal gate changes. Corrected stale Collector CLI/API version to match VersionPrefix (previous reports using an older version can be rejected by strict snapshot replay as intended). Actual native compilation is still required.

## Native test (Linux, fresh isolated directory only)
The manual `native-stability-dev.yml` has an independent `durable-mqtt` job, with actual Release Collector, Mosquitto loopback broker and QoS 1 Paho producer. No network or broker shared with production; local synthetic key. No authorization for a release.

```sh
dotnet build src/SwissFm.Collector -c Release -warnaserror
python -m pip install -r tools/requirements-collector.txt
# Install mosquitto using the Linux distribution package manager on the authorized runner.
python -B -I tools/qualifica_mqtt_durevole_dev.py --out ../native_4423 --cycles 3 --events 32
```

Cycles: initial acquisition; identical producer event and conflicting payload; forced Collector process kill after drain; broker remains active and queues a small batch to the persistent subscription; restart Collector; kill and restart broker, keeping Collector alive and requiring automatic reconnection with a new SUBACK before publishing. Each cycle verifies every receipt SHA (uppercase format in Collector), every sensor observation, empty spool, exact conflict payload and archive identity. It compares each HTTP row and cursor anchor (including terminal empty page) with the read-only SQLite snapshot after drain. Reports include progressive results, DLL hash and source tree hash, elapsed time, sampled RSS and DB/WAL size. Publisher PUBACK alone does not prove subscriber persistence. No messages are sent while broker is down. Broker persistence is disabled for the restart case; no test of broker disk recovery. The forced Collector kill is after drain, not a deterministic crash between ACK and spool processing; previous SQL tests cover transaction interruption but are not native evidence. No Geo API or full Collector–Geo pipeline qualification. Real probe status NOT_RUN if dependencies are absent.

## Optional local endurance
On an authorized dedicated Linux host, with time and disk resources:

```sh
python -B -I tools/qualifica_mqtt_durevole_dev.py --out ../soak_4423 --cycles 289 --events 32 --pause-seconds 300
```

This schedules 288 five-minute pauses (24 h plus actual execution time), 9,248 unique synthetic events, within the 20,000 event test limit. Not a continuous full-rate load, not a proof of memory leak absence; inspect all cycle records. Never run against production. Hosted CI job runs only the short test. No 24 h run has been performed here. Native SQLite, .NET, broker, Windows and GeoPackage requirements remain open. No release candidate.
