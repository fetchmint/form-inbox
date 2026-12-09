# Development

Everything builds and tests on Linux, macOS or Windows.

| Tool | Version |
|---|---|
| .NET SDK | 10.0 (see `global.json`) |
| Node.js | 24 or later |
| Azure Functions Core Tools | 4.x |
| Power Platform CLI (`pac`) | 2.x, as a .NET tool: `dotnet tool install --global Microsoft.PowerApps.CLI.Tool` |
| Docker | for Azurite |

## Layout

| Folder | What |
|---|---|
| `core/` | The rule engine, `net462;net10.0`, no dependencies. Most tests live here. |
| `relay/` | Azure Functions (isolated worker): intake, queue worker, blob sweeper. |
| `plugin/` | Plug-in package (.NET Framework 4.6.2): Custom APIs and plug-ins, thin wrappers around `core/`. |
| `pcf/` | React code components: Rule designer, Submission viewer, Setup page. |
| `solution/` | The Dataverse solution project (`FormInbox.cdsproj`). |
| `infra/` | Bicep for the relay; `azuredeploy.json` is generated from it. |
| `samples/` | Two demo forms and an API example. |
| `tests/` | xUnit tests for `core/` and `relay/`, plus build checks. |

## Run the tests

```bash
docker compose up -d                 # Azurite on 127.0.0.1:10400-10402
dotnet test --solution FormInbox.slnx
```

## Run the relay locally

```bash
cp relay/local.settings.example.json relay/local.settings.json   # set Dataverse__Url
az login                                                          # DefaultAzureCredential uses your sign-in locally
cd relay && func start --port 8400
```

Locally the relay signs in with `DefaultAzureCredential`: by default your own `az login` (so it acts with *your* Dataverse rights, usually System Administrator — fine for development, but not a test of the service role). To test with exactly the service roles, use a development app registration with only *Form Inbox Service* and *Form Inbox – allowed tables* and put `AZURE_TENANT_ID`, `AZURE_CLIENT_ID` and `AZURE_CLIENT_SECRET` in `relay/local.settings.json` (git-ignored). In Azure the relay uses its user-assigned managed identity instead (it only does so when the platform provides one).

## Deploy a development copy to Azure

```bash
azd env new forminbox-dev --location swedencentral
azd env set AZURE_RESOURCE_GROUP rg-forminbox-dev
azd env set DATAVERSE_URL https://<your-org>.crm4.dynamics.com
azd env set ALERT_EMAIL you@example.com
azd env set MAX_INSTANCES 2          # optional; the default is 10
az group create -n rg-forminbox-dev -l swedencentral
azd up                                # provisions (infra/main.bicep) and deploys the relay; packageUri stays empty
azd down --purge --force              # removes everything again
```

Then create the Dataverse application user for the `forminbox-relay-id` managed identity (`docs/setup.md` steps 3–4).

## Code components

```bash
cd pcf && npm ci && npm run build
npm start          # test harness on http://localhost:8402 with fake data
```

**Ship code components only through the solution.** Never `pac pcf push` into a test or client environment: it creates the controls through a temporary *PowerAppsTools_* solution, and later solution imports may not update them. Build `solution/FormInbox.cdsproj` and import the zip.

**Raise a control's version for every change.** Dataverse skips importing a code component whose manifest version didn't change, so the change silently never goes live. `npm run build` (and CI) fails when a control's sources changed without a version bump; after bumping `version` in its `ControlManifest.Input.xml`, record it with `node scripts/check-versions.js --update`. The Setup page is a canvas custom page, which embeds its own copy of the control: after a SetupPage version bump, open *Form Inbox setup* in Power Apps Studio, accept **Update code components**, save, publish, publish the app, and export the solution again so the `.msapp` in `solution/src/CanvasApps` carries the new copy.

React and Fluent UI are **platform libraries** and pinned to the versions Dataverse supports (React 16.14.0, `@fluentui/react-components` 9.46.2). Don't upgrade them with the rest.

## Plug-in package and solution

```bash
dotnet build plugin -c Release && tests/scripts/check-plugin-package.sh
dotnet build solution/FormInbox.cdsproj -c Release    # FormInbox.zip and FormInbox_managed.zip
```

The check asserts the package contains `FormInbox.Core.dll` (`dotnet pack` leaves out project references by default) and no Dataverse SDK assemblies. `net462` code can't be unit-tested on Linux without Mono, so all logic lives in `core/` and is tested on .NET 10.

## ARM template

`infra/azuredeploy.json` is generated: `az bicep build --file infra/main.bicep --outfile infra/azuredeploy.json`. CI fails when it's out of date.

## Releases

Tag `vX.Y.Z` on `main`. The release workflow builds the managed solution, the relay package (`released-package.zip`), the ARM template, `SHA256SUMS` and a CycloneDX SBOM, attests them, and creates a draft GitHub release. Update the version in `Directory.Build.props`, `solution/src/Other/Solution.xml` (`X.Y.Z.<build>`; raise the build number for every import into a test environment), the `packageUri` default in `infra/main.bicep` and the Deploy button URL in the README first.
