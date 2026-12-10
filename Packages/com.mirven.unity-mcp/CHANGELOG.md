# Changelog

## 0.1.0 (2026-10-30)

First release.

- MCP server inside the Unity Editor over Streamable HTTP (protocol 2025-06-18, older versions echoed), bound to localhost, with an Origin check.
- 21 tools: editor state, compile, console, play mode, menu, undo, selection, hierarchy, scenes, inspect, create, modify and delete objects, components, serialized properties, prefabs, asset search, materials, screenshots and EditMode tests.
- Every write is one Undo step. Read-only mode hides all write tools.
- Works in batch mode: new scripts load right after a compile, and calls during a reload get a clear retry message.
- Window → Unity MCP: status, port, read-only, client config snippets and recent calls.
- `tools~/smoke.py` protocol and tool checks, `tools~/demo.py` builds the README scene.
