# Validation record

Recorded on 2026-11-29 using the packaged Windows executable on the local computer. These are recorded checks, not a guarantee for every environment.

| Check | Recorded result |
|---|---|
| Console unit/service integration checks | 26 passed, 0 failed, 0 skipped |
| HTTP integration and load checks | 21 passed, 0 failed |
| Load batch | 10,000 valid POST events, all 10,000 persisted |
| Load duration | 119.74 seconds |
| P95 complete loopback HTTP round trip | 27.25 ms |
| Browser | No JavaScript errors in the exercised flow; no overflow at the tested mobile width |
| Restart | SQLite state/history and an authenticated cookie session survived an actual EXE restart |
| CSV sample | 200 observation records compared with filtered export; decision export checked |

Machine-readable evidence is in [validation](validation/). The live local database may contain more than one test batch; the load result describes one specifically identified batch.

## Experimental protocol

Four scenarios, five seeds each, three independent strategies per trial. Each model trace spans 3,600 seconds with a five-second step. Target: 400 lux. Artificial light contribution: 3 lux per brightness percentage point. Power: linear 1-36 W. Sensor noise: uniform [-12, 12] lux, seeds 1-5. Summary values include sample standard deviations.

S1 gradually changes daylight; S2 introduces a sudden daylight drop; S3 adds near-threshold fluctuations; S4 introduces missing/untrusted observations. S2 response time is the first sample after 1,800 seconds within 400 +/-20 lux. It is not a sustained settling-time measurement.

Mamdani reduced significant brightness changes against Threshold in S3. The hypothesis of lower error than Proportional was not supported in S1-S2 for this configuration. All strategies held brightness during degraded experimental intervals; a separate ablation is needed to establish a causal benefit of confidence gating.

## Remaining limitations

- No physical sensor/luminaire integration or measured electricity consumption.
- No continuous 60-minute telemetry reliability run; accelerated model time and a short load batch do not satisfy that requirement.
- Fixed fuzzy rules; no interactive rule editor.
- The Russian presentation guide includes historical screenshots and references to the original thesis; the thesis has not been updated automatically.

These limitations should remain explicit in presentations and publications.
