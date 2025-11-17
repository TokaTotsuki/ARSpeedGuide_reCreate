<!-- .github/copilot-instructions.md - guidance for AI coding agents working on ARSpeedGuide_reCreate -->
# ARSpeedGuide_reCreate — Copilot Instructions

Short, actionable notes to help an AI coding agent be productive in this repository.

1. Project overview
- Unity-based AR app that uses Google Maps/Places + Routes + ARCore Extensions (Geospatial) to render walking routes as AR anchors.
- Key runtime code lives in `Assets/Scripts/` (notably `ARNavigationManager.cs`, `GoogleApiHelper.cs`, `ApiDataModels.cs`).

2. Critical integration points (must-read files)
- `Assets/Scripts/GoogleApiHelper.cs`: handles HTTP calls to Google APIs. WARNING: an API key is hard-coded in `ApiKey` — do not commit new keys; recommend moving to secrets or environment-injection.
- `Assets/Scripts/ApiDataModels.cs`: JSON models for legacy and new Google Places/Routes APIs (classes `NewPlace`, `NewRouteResponse`, `LatLng`, etc.).
- `Assets/Scripts/ARNavigationManager.cs`: main AR flow — place search, wait for ARSession/Geospatial tracking, accuracy checks, place anchors using `ARAnchorManager`/`ResolveAnchorOnTerrainAsync`, decode polylines and draw route.
- Project settings referencing ARCore Extensions: `ProjectSettings/ARCoreExtensionsProjectSettings.json` and `Packages/manifest.json` for package dependencies.

3. Runtime behavior & important patterns
- Geospatial readiness: code waits for `ARSession.state == SessionTracking` and `EarthManager.EarthTrackingState == Tracking` and checks `CameraGeospatialPose.HorizontalAccuracy` before calling Routes API.
- Anchor creation pattern: `AnchorManager.ResolveAnchorOnTerrainAsync(lat, lng, 0, Quaternion.identity)` followed by instantiating `AnchorPrefab` under the returned anchor transform.
- Networking pattern: `GoogleApiHelper.SendPostRequest(url, jsonBody, fieldMask)` sets `X-Goog-Api-Key` header and `X-Goog-FieldMask` (new APIs). Responses are parsed with `Newtonsoft.Json`.

4. Build & test notes (project-specific)
- Open the project in the Unity Editor (use the `ARSpeedGuide_reCreate.sln` for code editing). Builds are performed via Unity Build Settings — Android target for ARCore.
- To test Geospatial features you must run on a supported Android device with ARCore, enable Geospatial mode in ARCore Extensions settings, and provide a valid Google Cloud API key with Places/Routes and Maps/AR permissions.
- The repo contains native packages under `Assets/Packages/` (e.g., `Newtonsoft.Json`) — prefer Unity package manager when updating dependencies.

5. Repository and secret guidance
- DO NOT commit new API keys or service account JSON files. The repo currently contains a hard-coded key in `GoogleApiHelper.cs` — treat it as sensitive and rotate it if used externally.
- Recommended `.gitignore` entries (project uses Unity):
  - `Library/`
  - `Temp/`
  - `Obj/`
  - `Build/`
  - `UserSettings/`
  - `*.csproj`, `*.sln` (optional: keep solution if you want IDE experience)

6. Common edits and examples
- When adding a new Google API call, follow `GoogleApiHelper` patterns: use `SendPostRequest` for new APIs and include `X-Goog-Api-Key` and `X-Goog-FieldMask` where appropriate.
- When modifying route rendering, keep `DecodePolyline` in `ARNavigationManager.cs` or move it to a small utility class and update usages in `DrawRoute`.
- For UI changes, the project uses TextMeshPro (`TMP_InputField`, `TMP_Text`) — prefer these components rather than legacy `UnityEngine.UI.Text`.

7. Where to look for more context
- Main AR flow: `Assets/Scripts/ARNavigationManager.cs`
- API helpers & models: `Assets/Scripts/GoogleApiHelper.cs`, `Assets/Scripts/ApiDataModels.cs`
- Packages: `Packages/manifest.json` and `Assets/Packages/`
- Project settings: `ProjectSettings/ARCoreExtensionsProjectSettings.json` (controls Geospatial mode)

8. Safety & PR guidance for humans
- Any PR that touches `GoogleApiHelper.cs` or adds a key must include steps to remove/rotate keys and document how secrets are injected at build/runtime.
- Run device tests on at least one Android device with ARCore and record short reproduction steps in PR description for Geospatial features.

If any of these points are unclear or you want the file merged differently, tell me which sections to expand or remove.
