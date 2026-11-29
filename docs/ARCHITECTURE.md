# Architecture and control algorithms

The application is a modular monolith. `Program.cs` configures HTTP routes, authentication, role policies, services, and database initialization. `Models` contains domain contracts. `Algorithms` contains interchangeable strategies. `Services` handles validation, state transitions, timing, and the simulated luminaire. `Persistence` contains EF Core entities. `Experiments` owns isolated scenario replay. `Components/App.razor` and `wwwroot` form the user interface.

## Algorithms

**Threshold:** with target 400 lux, readings below 360 lux request 100% brightness; readings above 440 lux request 0%. The inclusive 360-440 lux band preserves the previous confirmed level.

**Proportional:** incremental correction `u_next = clamp(u_previous + clamp(0.10 * error, -30, 30), 0, 100)`. This is an accumulated proportional increment, not a static classical proportional controller.

**FuzzyMamdani:** normalized error, illuminance trend, and confidence activate overlapping fuzzy rules. Min combines antecedents, max aggregates consequences, and a sampled centroid produces a brightness increment. This is a fixed rule-based controller, not a trained neural network.

One selected algorithm controls each zone. The comparison endpoint calculates all three proposals on an identical snapshot without commanding the luminaire.

## State and safety

Illuminance freshness is 30 seconds; occupancy freshness is five minutes. Low confidence below 0.25 blocks automatic correction. Missing data preserves the last acknowledged level. Explicit manual override is allowed during degraded operation and expires automatically. The default vacancy delay is 20 seconds.

Unique `(SensorId, EventId)` database keys prevent repeated observations from triggering a second control cycle. Event processing saves the observation, updated state, and decision atomically. Device commands are simulated; ACK, reject, and timeout are separate outcomes.

## Relation to the thesis

Chapters 1-2 describe the problem, data model, requirements, and acceptance criteria. Section 3.4 covers intelligent control; 3.5 covers storage. Sections 4.2-4.5 cover sensor handling, algorithms, interface, and integration. Chapter 5 covers software quality. Chapter 6 covers controlled comparisons. Appendix A contains the original prototype listings; final submission should synchronize those listings with this implementation.
