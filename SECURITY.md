# Security policy

## Reporting a vulnerability

Please report vulnerabilities privately through **GitHub security advisories**: on the repository, go to **Security** → **Report a vulnerability**. Don't open a public issue for security problems.

Include what you found, how to reproduce it and the version you tested. This is a best-effort open-source project: there are no response-time commitments, but reports are taken seriously and credited in the release notes if you wish.

## Supported versions

Only the latest release receives fixes. Update by importing the new solution and redeploying the relay from the same release ([docs/setup.md](docs/setup.md#update)).

## Scope

The relay (`relay/`), the Dataverse solution (`solution/`, `plugin/`, `pcf/`) and the deployment template (`infra/`). Your own Azure subscription, Dataverse environment and website configuration are out of scope. See [docs/security.md](docs/security.md) for the security model.
