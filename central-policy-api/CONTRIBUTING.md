# Contributing to Central Policy API

> Based on `guidelines-for-guidelines@v2.1.0`.

## Required git configuration

```bash
git config user.name
git config user.email
```

The user name must be a full name and the email must be configured before a
commit is created.

## Development workflow

- Use a feature or fix branch; do not push directly to `main` or `master`.
- Use Conventional Commits such as `feat:`, `fix:`, `docs:`, and `test:`.
- Keep each commit focused on one logical change.
- Do not commit build output, deployment packages, certificates, tokens, or
  connection strings containing passwords.

## Build and test

```bash
dotnet restore CentralPolicy.sln
dotnet build CentralPolicy.sln -c Release --no-restore
dotnet test CentralPolicy.sln -c Release --no-build
```

## Documentation

- Documentation is written in English.
- Update `docs/README.md` whenever a document status changes.
- Operational procedures belong in `docs/runbooks/`.
- Use `<API_HOST>`, `<TOKEN>`, `<SQL_SERVER>`, and similar placeholders.
- Document real technical issues in `docs/troubleshooting.md`.

## Deployment changes

Before changing the IIS deployment, read
[`docs/runbooks/deploy-iis.md`](docs/runbooks/deploy-iis.md). Production or
privileged changes require explicit owner approval and a verified rollback
path.
