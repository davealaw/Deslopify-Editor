---
name: Bug report
about: Something in the app is broken, crashes, or behaves wrongly
title: ''
labels: bug
assignees: ''
---

<!--
  If a RULE fired on prose you're happy with, that is not this template — please use
  "Rule suggestion or correction" instead. It has the fields that make a threshold
  actionable.
-->

## What happened

<!-- What you saw. -->

## What you expected

## Steps to reproduce

1.
2.
3.

Does it happen every time, or only sometimes?

## Your setup

- **Deslopify version:** <!-- the app menu → About Deslopify Editor. Include the commit
  hash after the "+" if one is shown — it identifies the exact build. -->
- **How you got it:** <!-- built from source with `dotnet run` / built the .app bundle with
  scripts/make-app-bundle.sh / downloaded a release -->
- **OS and version:** <!-- e.g. macOS 15.4 Apple Silicon, Windows 11, Ubuntu 24.04 -->
- **.NET SDK** (`dotnet --version`), if you built from source:

## The document, if it matters

<!--
  Size in words, and format (.txt / .md / imported .docx). Please DON'T paste a whole
  manuscript — the smallest passage that reproduces it is far more useful, and you keep
  your work to yourself. If it only reproduces on text you'd rather not share, say so;
  a description of the structure is often enough.
-->

## If it involves the AI features

- **Provider and model:** <!-- e.g. Ollama gemma3:27b, LM Studio, Claude Code CLI -->
- **Local or remote:**
- **The exact error text the app showed:**

<!--
  The app reads provider failures out of the response envelope, so its message is usually
  specific ("session expired", "claude not found on PATH"). Please quote it verbatim rather
  than paraphrasing — the wording is the diagnosis.
-->

## Anything else

<!-- Screenshots help a lot for anything visual. -->
