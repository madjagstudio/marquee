# Contributing

Issues and pull requests are welcome.

Marquee is licensed under the [PolyForm Noncommercial License 1.0.0](LICENSE), and MadJag Studios also offers
commercial licences. So that it can keep doing both, every contribution comes with this agreement: by submitting a
pull request, you confirm that the work is yours to give, and you grant MadJag Studios a perpetual, worldwide,
irrevocable, royalty-free licence to use, change and relicense your contribution under any terms, including
commercial ones. You keep the copyright in your contribution.

Before a pull request, build and test from the repository root:

```powershell
dotnet build -c Release
dotnet test -c Release
```

Tests must leave running editors and trays alone. See [Test isolation](docs/testing-isolation.md)
for named-object and temporary-folder rules and a manual coexistence check.
