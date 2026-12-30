# Frontend dependency audit

The 2026-12-30 local `npm audit` run reported 18 advisories: 5 high and 13 moderate. `npm audit --omit=dev` reported zero. Every affected package below is in the Angular CLI/build development dependency tree; none is shipped in the Angular browser bundle. Build agents still process downloaded packages, so the development exposure is real. CI installs the committed lockfile with `npm ci`; dependency changes require review. The application does not pass user-uploaded documents or archives to these tools.

| Package | Installed | Severity | Path and available fix |
| --- | --- | --- | --- |
| `@angular/build` | 21.2.34 | Moderate | Direct build tool; audit recommends Angular 22.3.2 (major). |
| `@angular/cli` | 21.2.34 | Moderate | Direct CLI; audit recommends Angular 22.3.2 (major). |
| `@sigstore/tuf` | 4.0.2 | Moderate | CLI via Sigstore/TUF; Angular 22 tooling required. |
| `@tufjs/models` | 4.1.0 | Moderate | CLI via TUF; Angular 22 tooling required. |
| `beasties` | 0.4.1 | High | Angular build CSS optimization; Angular 22 tooling required. |
| `css-select` | 6.0.0 | High | Build HTML/CSS parsing; Angular 22 tooling required. |
| `css-what` | 7.0.0 | Moderate | Build CSS selector parsing; Angular 22 tooling required. |
| `domutils` | 3.2.2 | High | Build HTML parsing; Angular 22 tooling required. |
| `glob` | 13.0.7 | Moderate | CLI package handling; patched releases require a new major transitive version. |
| `htmlparser2` | 10.1.0 | High | Build HTML parsing; Angular 22 tooling required. |
| `ignore-walk` | 8.0.0 | Moderate | CLI package listing; Angular 22 tooling required. |
| `minimatch` | 10.2.6 | Moderate | CLI package matching; Angular 22 tooling required. |
| `npm-packlist` | 10.0.4 | Moderate | CLI package listing; Angular 22 tooling required. |
| `pacote` | 21.5.1 | Moderate | CLI package handling; Angular 22 tooling required. |
| `semver` | 7.7.4 | Moderate | Build/CLI version parsing; Angular 22 tooling required. |
| `sigstore` | 4.1.1 | Moderate | CLI package verification; Angular 22 tooling required. |
| `tar` | 7.5.24 | High | CLI package extraction; fixed versions start at 8.2.1, outside the current parent range. |
| `tuf-js` | 4.1.0 | Moderate | CLI package verification; Angular 22 tooling required. |

`npm outdated` showed that all direct dependencies are already at the newest versions allowed by their current ranges. `npm audit fix --dry-run` proposed no compatible changes. A forced transitive major override could break CLI package extraction or build output, so it was not applied. Reassess the complete Angular 22 upgrade with its build and browser regression gates when a compatible migration is requested.
