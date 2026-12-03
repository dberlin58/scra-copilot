---
name: agent-eval-notes
description: Record an evaluation note about how an AI coding agent handled a task, for the ai-coding-agent-notes repo. Use when the user asks to log, write up, or review an AI-assisted change, or says "eval note".
---

# Agent evaluation note

Create one markdown file per task, named `YYYY-MM-DD-short-task-name.md`. Use only facts from this session and the user's own statements. Never invent a model name, version, or result. If a field is unknown, write "unknown".

## Template

```markdown
# <Task name>

- **Date:** YYYY-MM-DD
- **Agent and model:** <tool and model as shown in the UI, or "unknown">
- **Repo and commit:** <repo, commit hash before the change>

## Prompt
<The exact prompt given.>

## What the agent did
<Files changed and the approach, in two to four lines.>

## Verdict
<Correct | Partly correct | Wrong>, with a one-sentence reason.

## Failures found
- <Type: hallucinated API or package | shallow or gameable test | out-of-scope change | skipped requirement | wrong assumption | other>: <what happened, with file and line>

## How I checked
<What was run or read to find the problem.>

## Fix
<What was changed, or the prompt that would have prevented it.>

## Takeaway
<One lesson that applies to the next task.>
```

## Rules

- Keep each note to about one page.
- Remove secrets, tokens, and anything from an employer or real people.
- When two attempts are compared, add a "Which is better and why" section covering correctness, edge cases, regressions, and test strength.
- When a test passed without proving the requirement, say how it could be gamed and show the change that exposes it.
