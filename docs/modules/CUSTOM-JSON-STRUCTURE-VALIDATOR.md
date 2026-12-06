# Custom JSON structure check

The check is a manual, offline action on **text pasted for inspection**. It is
not permission to read the selected configuration from storage, run either
core, load a template, resolve a domain, start or change a connection,
or import/edit the configuration. The paste buffer is temporary. Do not retain
it, attach it to reports, or echo values or parse exceptions in UI or logs.

- Ask the user whether the pasted text is for Xray or sing-box.
- Bound input to 262,144 UTF-8 bytes and 32 nested object/array containers before
  allocating or recursively inspecting unbounded data. Reject invalid syntax,
  comments, duplicate decoded object keys anywhere, and extra root values.
- Require an object root and a nonempty `outbounds` array. Validate
  `inbounds` only if present; if present it must be an array. Entries in both
  arrays must be objects. In Xray use a nonblank string `protocol`; in sing-box
  use a nonblank string `type`. A provided nonblank string `tag` must not repeat
  within the same direction. Do not equate any unknown value with installed
  core support. Unknown keys are not errors by themselves.
- Report fixed reason codes with localized copy, without raw identifiers,
  config lines, URLs, credentials or command output. A pass means structure
  only: the native core, settings, dependencies and connection remain untested.
- Treat the shared fixtures as acceptance examples, not evidence that either
  runtime actually passed them. The canonical fit for the Modules screen is
  an explicit local action, not an enabled switch, background probe or preset.

Known examples and generated-bound cases live in
[fixtures/custom-json-structure.v1.json](fixtures/custom-json-structure.v1.json).
