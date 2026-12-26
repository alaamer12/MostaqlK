## Feature flag checklist (only if this PR adds, changes, closes or removes a flag)

MostaqlK runs `/ff` at the **scale** tier — see
[`docs/feature-flags/README.md`](../docs/feature-flags/README.md) and
[`docs/decisions/ff-scale-and-fc-matrix-architecture.md`](../docs/decisions/ff-scale-and-fc-matrix-architecture.md).

**All tiers**
- [ ] Needs a flag? (not a permission, not a trivially revertible change)
- [ ] Safe default chosen on purpose (`ops`: on; `release`/`experiment`/`permission`: off)
- [ ] Enforced on the server; when OFF the feature looks like it doesn't exist (404, no job, no payload entry, no leaked flag name)
- [ ] Tested ON and OFF, and provider/evaluator failure falls back to the safe default
- [ ] `Review by` date set; owner is a team, not a person
- [ ] If the feature is closed by removing code or is on several platforms: dossier included, reopen steps written, `ff_check.py` passes

**scale (this repo)**
- [ ] Name matches `<type>.<domain>.<sub_feature>[.<scope>]` with `ops`/`rel`/`exp`/`perm` prefix matching the declared type
- [ ] Declared in the owning tier's flag catalog (`MostaqlKFlags` / `MobileFlags` / `AdminFlags` / `TelegramFlags`) — never raw strings, never in `MostaqlK.Foundation`
- [ ] Registry row added/updated in `docs/feature-flags/README.md` (type, mode, status, parent, platforms, owner, review-by, cleanup ticket, dossier)
- [ ] Parent set where a module/section master switch exists; resolved once in `FlagRuleEngine`, never re-checked per call site
- [ ] Release/experiment: cleanup ticket linked (`XXX-123`) and scheduled 1–2 sprints after release
- [ ] Consumers read the domain facade (`ISourcesFeatureFacade`, `IMobileFeatureFacade`, …), not `IFeatureFlagEvaluator.IsEnabled` directly
- [ ] `ff_check.py --strict` passes
