# Display policy checks

Run `dotnet test Tests/Display.Tests --filter ShaderDependencyTests` for a quick check without opening Unity. It verifies the shared UI Toolkit panel's theme, scale mode and built-in shader references. It also checks literal project shader names and Resources paths in C# and traces shaders outside Resources through the graphics and quality settings. Use a built player to verify dynamic lookups, shader compilation and rendering on the target platform.

Run `dotnet test Tests/Display.Tests/Pal3.Display.Portable.Tests.csproj` with the SDK pinned by `global.json`. The project compiles the same platform-independent policy, controller and Android C# adapter used by Unity. The JNI test doubles cover pending/failed/stale receipts, lifecycle invalidation and missing-activity backoff; they do not emulate Android display behavior.

Compile `Assets/Plugins/Android/DisplayRequestState.java` with `Tests/Display.Tests/DisplayRequestStateTest.java` using Java 8 or newer, then run `DisplayRequestStateTest`. Compile both Android plugin sources against the installed Android SDK's `android.jar` to check API signatures.

The architecture is:

- `FrameRatePolicy`: nominal rates, available options, best achievable mobile rate and desktop synchronization decisions; no Unity dependency.
- `DisplayController`: low-frequency capability refresh and request coordination; accepts an `IDisplayPlatform` and exposes the read-only `IDisplaySettings` menu contract.
- `UnityDisplayPlatform`: desktop window display and iOS Unity/ProMotion capabilities. It does not create another display link or change system modes.
- `AndroidDisplayPlatform` and Java bridge: capability snapshots, generation receipts, rate-bounded retry and surface lifecycle handling. The C# policy is the only mode-selection implementation. The window and surface requests share Unity/Swappy's effective target.
- `RenderingSettingsManager`: owns the controller, applies the resulting Unity settings and forwards focus/pause invalidation. Manual render scale is independent.

The `display-rules` CI job runs the portable C# tests and compiles/runs the pure Java receipt tests with Java 8 compatibility. Tests inject a diagnostic sink to check retry log throttling; the production factory connects that sink to `EngineLogger`.

Real-device checks remain necessary for OEM request acceptance, Swappy interaction, resume/lock/unlock, display changes, and iOS power/thermal restrictions. Passing protocol tests or accepting a request is not proof that a display switched modes.
