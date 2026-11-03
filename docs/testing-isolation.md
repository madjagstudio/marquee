# Test isolation

Tests must leave running editors and trays alone.

- Use a new `Marquee.Tests.TestSupport.TestKernelNames` scope for each independent
  scenario involving named kernel objects. Reuse its names for cooperating handles;
  `Local(purpose)` and `InSession(sessionId, purpose)` preserve same-session aliases.
  Never create or signal production names.
- Use newly created, full-GUID temporary roots for themes and path-derived locks,
  including theme lookup, import and recovery. Copy sample themes before opening
  them; never use the shared temporary folder or real user data as a root.
- Use fakes for process and service effects. Release only handles and child
  processes the test created.

## Check coexistence by hand

In a disposable interactive Windows session, launch a dedicated editor and tray
from a separate build folder, open a disposable copied theme, and run
`dotnet test -c Release` from the test checkout. Check that both applications stay
open throughout and that editor interaction and the tray menu still work afterward.
Record the build and Windows session used for the check.
