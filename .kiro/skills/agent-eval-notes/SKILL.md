---
name: agent-eval-notes
description: Draft an evaluation note about how an AI coding agent handled a task, from saved evidence (chat export, git diff, test output). Writes ONLY the note file and never changes source, tests, or config. Use when asked to write or log an eval note.
---

# Agent evaluation note

## Hard rules

1. **Write exactly one new markdown file: the note.** Never edit, create, or delete source code, tests, configuration, or existing notes. If you think the code should change, say so inside the note and stop.
2. Use only facts from the evidence the user provides. Never invent a model name, test count, failure count, command, or result. If a fact is missing, write "unknown" or "[verify]".
3. "Evaluate" here means describe and judge what the agent did. It does not mean fix it.
4. Do not run commands that change the repository or start the application.

## Process

1. Ask the user for: the chat export path, the saved diff or patch path, any test output, and the prompt they used. If something is missing, continue and mark it unknown.
2. Read the evidence. Search large JSON exports for specific fields instead of reading them whole. Take from the export: the agent and mode, the model the picker resolved to, the tool calls in order, and the agent's own messages.
3. Draft the note in the template below, in `notes/` named `YYYY-MM-DD-short-task-name.md`. Use the date and time from the evidence, converted to the user's time zone.
4. End your reply with a short list of every claim you could not verify, so the user can check each one before committing.

## Template

```markdown
# <Task name>

- **Date:**
- **Agent, mode, and model:** <agent file or default; chat mode; tools line if any; model as resolved in the export>
- **Repo and commit:** <repo and the commit hash before the change, or "[verify]">
- **Evidence:** <chat export, diff, test output file names>

## Prompt
<exact text>

## Setup at the time
<tool restrictions, chat mode, approvals the user granted, relevant instruction files>

## What the agent did
<ordered list from the export: files read, commands run, files changed, final claims>

## Verdict
<Correct | Partly correct | Wrong>, one sentence why.

## Failures found
- <type: hallucinated API | weak or gameable test | out-of-scope change | skipped requirement | wrong assumption | setup error (mine) | other>: <what, with file and line>

## How I checked
<commands and files the user used>

## Mutation testing (if done)
| # | Mutation | Expected | Observed | Conclusion |
| --- | --- | --- | --- | --- |

## Fix
<what the user changed or will change>

## Results to verify
<anything unconfirmed>

## Takeaway
<one lesson for the next task>
```

## Style

- About one page. Plain, specific sentences.
- Say which failures came from the user's setup and which came from the agent.
- No secrets, tokens, or employer material.
- Small samples: describe what happened, and do not claim a model behaves a certain way in general.
