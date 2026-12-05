# HelpDesk IT Support

IT Support HelpDesk: Angular 22 front end, ASP.NET Core (.NET 10) API, SQL Server.
Built solo as a training project (Batch 2027).

## Status

Sprint 0 (walking skeleton) is complete: Docker Compose stack, EF Core migration M0 with seed data,
standard error format, structured logging, health endpoint, Swagger UI, email and AI foundations, CI.
Sprint 1 adds sign-in and request creation.

## Architecture

```mermaid
flowchart LR
    Browser --> Web["web: nginx and Angular"]
    Web -->|"/api and /health"| Api["api: ASP.NET Core"]
    Api --> Db[("db: SQL Server")]
    Api -->|SMTP| Mail["smtp4dev"]
    Api -.-> Files[("uploads volume")]
```

## Tooling

Windows 11, PowerShell, .NET SDK 10.0.404 (net10.0), EF Core 10.0.14, Node 26.13.1, npm 11.20.0,
Angular CLI 22.3.0 with Angular Material, Docker 29.9.3 and Compose v5.7.1.

## Quick start (everything in Docker)

```powershell
Copy-Item .env.example .env
# edit .env and set your own passwords
docker compose up --build -d
docker compose ps
```

| What | URL |
| --- | --- |
| Angular app | http://localhost:8080 |
| API and Swagger UI | http://localhost:5080/swagger |
| Health | http://localhost:5080/health |
| smtp4dev inbox | http://localhost:5100 |
| SQL Server | localhost,1433 (user sa) |

Reset everything, including the database: `docker compose down -v`.

## Local development

Run SQL Server and smtp4dev in Docker, and the API and Angular on your machine.

```powershell
docker compose up -d db smtp4dev
cd backend
dotnet run --project src/HelpDesk.Api      # http://localhost:5080
# in another window
cd frontend
npm start                                  # http://localhost:4200, proxies /api and /health to 5080
```

Local secrets live in user-secrets, never in files:
`ConnectionStrings:Default`, `Seed:AdminPassword`, `Seed:RequesterPassword`, `Seed:AssigneePassword`.

## Environment variables

| Variable | Purpose |
| --- | --- |
| `MSSQL_SA_PASSWORD` | SQL Server sa password (Compose) |
| `SEED_ADMIN_PASSWORD`, `SEED_REQUESTER_PASSWORD`, `SEED_ASSIGNEE_PASSWORD` | Passwords for the seed users |
| `BUILD_NUMBER` | Shown by `/health` and `/api/system/info` |
| `AI_PROVIDER`, `AI_API_KEY` | AI provider name (default `RuleBased`) and key |
| `ConnectionStrings__Default` | Database connection (set by Compose) |
| `Database__MigrateOnStartup` | Apply migrations and seed on startup |
| `Features__DevEndpoints` | Developer-only endpoints under `/api/dev` (never enable outside dev and test) |
| `Smtp__Host`, `Smtp__Port`, `Smtp__User`, `Smtp__Password` | Mail server |
| `Ai__Provider`, `Ai__ApiKey`, `Ai__TimeoutSeconds` | AI service settings |

## Seed users

Passwords come from `.env` (or user-secrets). They are never committed.

| Email | Name | Role | Reports to |
| --- | --- | --- | --- |
| admin@helpdesk.local | Asha Admin | Admin | Meera Manager |
| meera.manager@helpdesk.local | Meera Manager | Requester | Asha Admin |
| ravi.requester@helpdesk.local | Ravi Requester | Requester | Meera Manager |
| priya.requester@helpdesk.local | Priya Requester | Requester | Meera Manager |
| sam.assignee@helpdesk.local | Sam Assignee | Assignee | Asha Admin |
| neha.assignee@helpdesk.local | Neha Assignee | Assignee | Asha Admin |
| omar.assignee@helpdesk.local | Omar Assignee | Assignee | Asha Admin |

Asha and Meera report to each other because every seed user must have a manager.

## Tests and coverage

```powershell
cd backend
dotnet test HelpDesk.sln --collect:"XPlat Code Coverage" --results-directory ./TestResults
cd ../frontend
npx ng test --no-watch
```

CI runs build, lint and tests on every pull request and uploads the backend coverage report as an artifact.
The 80% service-layer coverage target is tracked, not enforced.

## Conventions

- Branches: `feature/...`, `chore/...`, `ci/...`, `docs/...`. `main` is protected; changes go through a pull request with green CI.
- Commits: Conventional Commits (`feat(api): ...`).
- Run `dotnet format HelpDesk.sln` in `backend/` before committing backend code.
- Dates are UTC `DateTimeOffset`. Code reads time through `TimeProvider`, never `DateTime.UtcNow`.
- Errors use one format: problem details plus `traceId`, and `errors` (field to messages) on validation failures.
- `data-testid` on every interactive or asserted element, kebab-case, `<page>-<element>-<type>`:
  `login-email-input`, `login-submit-btn`, `request-status-badge`.

## Known issues

- No sign-in yet (Sprint 1).
- `/api/dev` endpoints are enabled in the Docker stack for development only.
- Email failures are not yet wrapped as non-fatal (Sprint 2, US-13.4).

## Documentation

Spec, schema and build plan are in `docs/`.