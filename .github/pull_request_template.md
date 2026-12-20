## Summary
Describe what changed and which blueprint phase/section it supports.

## Checklist
- [ ] `CodeScope.Domain` has no forbidden dependencies
- [ ] No uploaded binary, script, or build target is executed during static analysis
- [ ] `dotnet build CodeScope.sln` passes with 0 errors
- [ ] `dotnet test CodeScope.sln` passes
- [ ] No secrets, `.env`, `data/`, or `*.db` files committed
