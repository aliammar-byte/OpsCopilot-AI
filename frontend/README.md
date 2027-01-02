# OpsCopilot web

The Angular interface gives teams a responsive view of operational records, approvals, Copilot, documents, workflows, reports, and alerts.

## Problem and solution

Daily requests and operational data are hard to track across disconnected tools. This UI organizes the API's tenant scoped features into a single workspace with loading and error states.

## Features

- Registration, login, private fictional demo, dashboard, record search, and approval controls.
- Record creation controls reflect module roles; approval controls appear for managers and admins.
- Record forms link employees to departments, products to suppliers, and purchases to products.
- Expired access tokens rotate through one shared refresh request, with browser state updated on success or expiry.
- Copilot conversations, document upload and questions, workflow editing and run history.
- Reports, alerts, forecasts, notifications, and administration screens.
- Operational records use selectable tables, server-side name sorting, and accessible New/View/Edit/Delete dialogs. Current-page and all-matching selection are distinct. Bulk deletion retains per-record results and normal server safeguards. Result notifications appear in the lower-right for four seconds while import reports stay visible.
- Administrators can delete all records in a module or empty their workspace data using typed confirmation. The workspace reset retains the account, members, audit history, and AI limits; no control deletes other tenants' data.
- The top-right core-service indicator checks API and SQL readiness once on load and on manual retry. It shows waking, ready, or unavailable without periodic traffic.
- CSV/JSON imports with responsive scrollable previews, reduced-motion loading feedback, confirmed-row progress, separate created/skipped/failed counts, and safe continuation after an interrupted batch. Workspace settings remain disabled until their saved values load.

## Tech stack

Angular 21 and strict TypeScript support typed enterprise UI development. Angular Material supplies accessible controls, Tailwind CSS supports responsive layout, and SignalR streams notifications.

## Architecture

```mermaid
flowchart LR
  Browser[Angular pages] --> HTTP[API service and interceptors]
  HTTP --> API[OpsCopilot API]
  API --> Hub[SignalR notifications]
  Hub --> Browser
```

## Prerequisites and getting started

Use Node.js 24 and npm 11. Start the API and services with the [root README](../README.md) commands, then run:

```powershell
cd frontend
npm ci
npm start
```

Open `http://localhost:4200`.

## Configuration

The development proxy in `proxy.conf.json` forwards API requests to `http://localhost:5050`. No client environment variables are read. Managed Pages Functions use runtime `API_ORIGIN` and `API_PROXY_KEY` to reach Render over HTTPS without exposing credentials in the Angular bundle.

## Usage

Create a workspace or open the one hour demo. Add records from the sidebar, decide pending requests in Approvals, and use the other pages for analysis and automation. Demo data is fictional, isolated, and write restricted.

## Testing

```powershell
npm run build
npx prettier --check "src/**/*.{ts,html,css}"
```

With the API and dependencies running, use `npm run test:e2e`. The checked in Playwright journeys cover workspace registration, records, approvals, report download, mobile login, demo isolation, and access token refresh.

## Deployment

`npm run build` writes static assets to `dist/frontend/browser`. The multi-stage Dockerfile builds them into Nginx for local Compose. For the managed demonstration, Cloudflare Pages serves the same assets and Pages Functions proxy `/api` and SignalR to Render over HTTPS. The image and Pages Functions bundle passed local build checks. No public host is verified.

## Project structure

```text
src/app/       Feature pages, API service, authentication interceptor
src/styles.css Global UI styles
e2e/          Playwright browser journeys
proxy.conf.json Local API proxy
```

## Roadmap and limitations

Public HTTPS, domain routing, and backup restore still need verification on an eligible host. The checked-in browser journeys cover documents, workflows, demo isolation, and a responsive accessibility baseline; exhaustive WCAG conformance has not been established.

## License and author

Copyright 2026 Ali Ammar. No redistribution license has been granted.

Table and dialog behavior follows [Carbon data-table guidance](https://www.carbondesignsystem.com/building-blocks/core/components/data-table/guidelines) and [W3C modal dialog guidance](https://www.w3.org/WAI/ARIA/apg/patterns/dialog-modal/). Native dialogs provide modal focus containment and Escape handling.
