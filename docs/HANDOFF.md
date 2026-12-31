# BrewIoT — first Codex task

## How to use the handoff

1. Open the BrewIoT repository (https://github.com/bijington/BrewIoT) in Codex, on a working branch based on the latest intended main commit. Confirm the remote/branch.
2. Extract the handoff archive into the repository root. If AGENTS.md or a docs file already exists, review and merge rather than blindly overwriting it.
3. Commit the planning documents if desired; do not include application code changes until the first audit is reviewed.
4. Start Codex with the prompt below. Subsequent coding sessions can use the issue IDs in ROADMAP.md (e.g. “Implement BIOT-004, follow AGENTS.md, include tests and report acceptance evidence”).

The static review behind the spec used commit bd80ccfde86df566ac7ba9cae3e54e62f4745123. It did not compile or hardware-test the repository. The audit should establish the actual current state. The deliverable is a draft design and plan; none of the issue items is pre-verified or pre-completed.

## Copy/paste prompt

> Read AGENTS.md, docs/SPECIFICATION.md and docs/ROADMAP.md in full. Work on milestone M0 (BIOT-001 through BIOT-003) only, starting with a read-only source audit and baseline builds/tests where possible. Do not make substantial architectural code changes yet.
>
> Establish the checkout commit, SDK/package requirements, active solution projects and project references, Linux path/casing issues, and baseline build/test outcomes. Identify reusable code and obsolete/scaffolded code. Map existing models and data migration risks against the new specification. Check whether the suggested project boundaries are worthwhile, simplify where appropriate, and identify critical compatibility spikes (MAUI target workloads and Meadow options) without blocking the Pi-first plan.
>
> Produce docs/AUDIT.md with findings, evidence from repository files, commands/results, explicit unknowns and a recommended sequence of small changes. Update the roadmap only where findings warrant it, documenting any departure from the spec. List choices requiring my confirmation. Do not delete legacy code or user data, deploy to hardware, push the branch, or implement the remaining milestones. Stop after presenting the audit and proposed implementation sequence for my review.
>
> The fixed product decisions are: fermentation/conditioning/cold crash automation only for P0; Pi first, Meadow later; configurable local network-loss policy; full beer-recipe schema with temperature-profile workflows initially; Web/MAUI parity; SQLite default and tested PostgreSQL portability; existing code can be redesigned or removed when justified. A simulated device and local safety-first execution are essential.

## Review checkpoint

Approve or adjust the target solution layout, migrations and next issue after reviewing the audit. Establish any existing data that needs preservation, supported MAUI target platforms, and physical controller details before their respective milestones. No hardware details are needed to start M0. Do not declare a task complete merely because code was generated.
