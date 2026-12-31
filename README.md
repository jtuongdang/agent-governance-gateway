English | [Tiếng Việt](README.vi.md)

[Demo video](docs/demo/sentinel-web.mp4?raw=true) · [Operations guide](docs/OPERATIONS.md) · [Architecture](ARCHITECTURE.md) · [UML and ERD](docs/UML/README.md) · [Verification](VERIFICATION.md)

# Sentinel

> **Let AI agents propose. Let people approve.** A gateway that checks identity, policy and approval before an agent's action runs, and keeps a tamper-evident log of what happened.

[![License: PolyForm Noncommercial](https://img.shields.io/badge/License-PolyForm%20NC%201.0.0-yellow.svg)](LICENSE)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)
![React](https://img.shields.io/badge/React-TypeScript-3178c6)
![PostgreSQL 16](https://img.shields.io/badge/PostgreSQL-16-336791)
![MCP](https://img.shields.io/badge/MCP-stdio-d97757)
![Status: demo](https://img.shields.io/badge/Status-demo-lightgrey)

![Approval inbox showing a refund request for order ORD-1002](docs/desktop/inbox.png)

---

## Overview

Sentinel sits between AI agents and the tools they want to use. The demo scenario is a shop's order desk: agents can read orders, add notes and request refunds. Small refunds go through on their own. Larger ones wait for a person.

```
Agent: "Refund ORD-1002 300000"
  → Gateway checks the agent key, the user and the branch
  → Policy: 250,000 ₫ already refunded + 300,000 ₫ = 550,000 ₫, over the limit
  → Ticket lands in the approval inbox
  → A finance approver signs off, the refund runs once, the agent gets the receipt
```

Orders, refunds and payments are simulated. The screens are in Vietnamese.

---

## Demo

[![A 300,000 ₫ refund is held by policy, approved by a person, then executed](docs/demo/preview.gif)](docs/demo/sentinel-web.mp4?raw=true)

**[⬇ Download the full video](docs/demo/sentinel-web.mp4?raw=true)** (MP4, 9 MB, 45 seconds, Vietnamese narration, [subtitles](docs/demo/sentinel.vi.srt)) or the **[vertical version](docs/demo/sentinel-vertical.mp4?raw=true)** (6 MB). Terminal output is shortened.

---

## Showcase

| Policy editor | Agent permissions |
| :---: | :---: |
| ![Policy matrix and condition editor](docs/desktop/policies.png) | ![Agent tool permissions and budgets](docs/desktop/directory.png) |
| **AI Playground** | **Tool registry** |
| ![A proposed order lookup and its result](docs/desktop/play.png) | ![Tool status and versions](docs/desktop/registry.png) |
| **Traces and cost** | **Operations overview** |
| ![Model calls and event log](docs/desktop/monitor.png) | ![Daily decisions, cost and notifications](docs/dashboard.png) |

---

## Features

- **Approval by amount**: refunds are judged on the running total for the order, so splitting one large refund into small ones does not get around the rule
- **Separation of duties**: you cannot approve your own request, and the first approver cannot also give the second approval
- **No double payment**: if a response is lost, a retry finds the existing receipt instead of paying again
- **Hash-chained audit log**: editing an event, or deleting one from the middle, is detected
- **Policy simulation**: try a draft policy before publishing it
- **Cost limits** per day and per trace for model calls
- **Sign-in** with password and TOTP, or through OIDC, with roles and branches
- **Agent access** through a Python CLI or MCP over stdio
- **Model choice**: a built-in mock by default, local Ollama, or any compatible Chat Completions API

### Refund rules

| Total refunded on the order | What happens |
| --- | --- |
| Up to 500,000 ₫ | Runs without approval |
| Above 500,000 ₫ | One approver |
| Above 1,000,000 ₫ | Two different approvers |

---

## Installation

You need Docker with Compose 2.24.4 or later, Python 3.11 or later, and OpenSSL. The first start downloads images and packages.

```sh
git clone https://github.com/jtuongdang/agent-governance-gateway.git
cd agent-governance-gateway
bash infra/https.sh
```

Open <https://localhost:8443>. The certificate is self-signed, so your browser will ask you to confirm it.

Your accounts are created in `.local/enrollment.json`. Add an account's `seed` to an authenticator app, then sign in with its username, password and six-digit code. Keep that file private.

Stop the services and keep your data:

```sh
bash infra/https.sh down
```

---

## Usage

For development, start the HTTP version. It uses separate data from the HTTPS one.

```sh
bash infra/up.sh
```

Then act as an agent:

```sh
bash infra/agent.sh 'Read ORD-1001'
bash infra/agent.sh 'ORD-1001 note: Customer returned the item'
bash infra/agent.sh 'Refund ORD-1002 300000 cd710278-72e8-4241-a502-4ef5a261b802' --wait 180
```

The refund waits up to 180 seconds for a decision. Open <http://127.0.0.1:5178>, sign in as `financeapprover`, open the ORD-1002 ticket and choose **Phê duyệt** (Approve). The agent then receives its result.

Stop it with `bash infra/down.sh`.

---

## Testing

```sh
bash infra/check.sh
```

This builds everything and runs the unit, HTTP, browser and MCP tests against temporary databases. It needs Docker, .NET SDK 10, Node.js 22.12+ or 24, Chrome and free ports 5178, 55432, 56379, 57443 and 57444. Stop the HTTP demo first.

The last recorded local run passed 23 of 23 unit tests and 13 of 13 browser scenarios. The hosted CI workflow [passed on `2efbc54`](https://github.com/jtuongdang/agent-governance-gateway/actions/runs/52791350508). [Verification](VERIFICATION.md) lists what has and has not been tested.

---

## File structure

```
agent-governance-gateway/
├── gateway-api/            # .NET gateway: policy, approval, execution, audit
├── mock-downstream-api/    # Simulated orders, refunds and receipts
├── agent-runtime/          # Python CLI and MCP server
├── ops-console/            # React admin console
├── contracts/              # OpenAPI files for the three APIs
├── infra/                  # Compose files and start, stop and check scripts
├── tests/                  # Integration tests
└── docs/                   # Operations guide, UML, screenshots
```

---

## Troubleshooting

| Symptom | Cause | Fix |
|---------|-------|-----|
| Browser warns about the certificate | It is self-signed for localhost | Confirm it for this address |
| `check.sh` stops because a port is in use | The HTTP demo is still running | Run `bash infra/down.sh` first |
| Accounts or signed data stop working | Keys in `infra/.env` or `.local/` were replaced while the database was kept | Keep the keys and the database together |

## Limits

Sentinel is for development and demos: one organisation, three business tools and fixed roles. Real payments, multiple replicas and recovery after losing the host have not been accepted for production use.

## License

[PolyForm Noncommercial 1.0.0](LICENSE) © 2026 J Tuong. Third-party components keep their own licenses, listed in [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt).
