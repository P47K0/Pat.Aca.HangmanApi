# Hangman API

An ASP.NET Core Web API where two AI agents play Hangman against each other in real time — with an optional third seat for a human player. This is a SignalR-based rewrite of an earlier Hangman project built while studying for the Microsoft Azure **AI-102** (Azure AI Engineer Associate) certification — see [SKOrchestrationPractice](https://github.com/P47K0/SKOrchestrationPractice) and [AgentFrameworkPractice](https://github.com/P47K0/AgentFrameworkPractice) for the earlier practice iterations.

## What it does

- Two LLM-backed agents (`AgentA`, `AgentB`) take turns guessing letters, orchestrated with [Microsoft Semantic Kernel](https://github.com/microsoft/semantic-kernel) against a chat-completion model served via [Cloudflare Workers AI](https://developers.cloudflare.com/workers-ai/).
- Every turn is pushed to connected clients in real time over [SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction).
- A visitor can opt in to play as a third guesser (`Human`) — the backend suspends the turn loop and waits for a `POST /api/hangman/{gameId}/guess` call instead of an agent's move.
- Games are capped at a 5-minute wall-clock limit, so an abandoned game (e.g. a human turn nobody answers) never sits alive forever.

## Architecture

- **API** — `Pat.Aca.HangmanApi`: ASP.NET Core (.NET 10) Web API + SignalR hub, deployed as a container to **Azure Container Apps**.
- **Agents** — Semantic Kernel `ChatCompletionAgent`s calling an OpenAI-compatible model through Cloudflare Workers AI.
- **Frontend** — `Pat.Aca.HangmanApi/Frontend/CloudflareWorker.js`: a Cloudflare Worker that serves the demo page and proxies API/SignalR traffic to the container app.
- **CI/CD** — GitHub Actions builds the container, pushes it to Docker Hub, and deploys to Azure Container Apps via OIDC login (see `.github/workflows/docker-publish.yml`).

## Try it

Live demo: **[llm-hangman-demo.koorevaar.com](https://llm-hangman-demo.koorevaar.com/)**

Interactive API docs (Swagger) are available in Development at `/swagger`.

## Privacy note

The live demo logs the visitor's IP address (via Cloudflare's `CF-Connecting-IP` header) on each game start, for basic abuse monitoring. There's currently no retention policy on this data, and the database column is misleadingly named `client_hash` even though the IP is stored raw, not hashed.

## Tech stack

.NET 10 · ASP.NET Core · SignalR · Microsoft Semantic Kernel · Cloudflare Workers AI · Cloudflare Workers · Azure Container Apps · Docker · GitHub Actions

---

Built by [Patrick Koorevaar](https://www.koorevaar.com). The human-player mode was implemented in collaboration with Claude Code.
