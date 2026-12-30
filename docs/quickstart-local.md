# Run it locally

Runs the Gateway on one developer machine with synthetic data, with no Auth0, Tailscale or Bitwarden account. It serves MCP to a locally signed token. The web and mobile apps need a real sign-in provider, so to use them follow the [host quickstart](quickstart.md). Never use this setup for real records.

You need Git, the .NET SDK named in `global.json` and PostgreSQL 18 running on this machine. Node.js 26.15.1 or later is needed only for the [web app](web-app.md) and [mobile app](mobile-setup.md).

The steps below write to the .NET User Secrets of `Sailfold.Gateway`. Skip them on a machine that already runs a real host, because they overwrite its settings.

## 1. Clone and build

```powershell
git clone <repository-url> sailfold
```

```powershell
Set-Location sailfold
```

```powershell
dotnet build Sailfold.slnx
```

The build should end with `0 Error(s)`.

## 2. Create a database

`createdb` is in PostgreSQL's `bin` folder. It asks for the password you chose when you installed PostgreSQL.

```powershell
& 'C:\Program Files\PostgreSQL\18\bin\createdb.exe' -h 127.0.0.1 -U postgres --template=template0 --encoding=UTF8 --locale-provider=builtin --builtin-locale=C.UTF-8 sailfold_local
```

## 3. Configure

Copy [the example settings](../Sailfold.Gateway/user-secrets.example.json) to a file outside the repository, replace both `replace_with_` values, and load it:

```powershell
Get-Content "$HOME\sailfold-local.json" | dotnet user-secrets set --project Sailfold.Gateway
```

Delete the copy afterwards. [Configuration](configuration.md) explains each setting.

## 4. Migrate and run

```powershell
dotnet run --project Sailfold.Gateway -- --migrate
```

Expect `Database is up to date.` Then start the Gateway in Development mode, which is the only mode that accepts a locally signed token:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'; dotnet run --project Sailfold.Gateway
```

## 5. Check it

In a second window, from the same folder:

```powershell
Invoke-RestMethod http://127.0.0.1:5190/healthz
```

```powershell
$token = dotnet run --no-build --project Sailfold.Gateway -- --mint-dev-token dev-user
```

```powershell
Invoke-RestMethod http://127.0.0.1:5190/mcp -Method Post -Headers @{ Authorization = "Bearer $token"; Accept = 'application/json, text/event-stream' } -ContentType 'application/json' -Body '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"list_pets","arguments":{}}}'
```

The first returns `status: ok` and the last returns an empty list. The token lasts an hour.

## Run the tests

Database tests are skipped unless `SAILFOLD_TEST_DB` names a scratch database whose name contains `test`. [`create-test-database.ps1`](../scripts/create-test-database.ps1) reads the real database's connection string from Bitwarden, so without Bitwarden set the variable yourself, using a role that has `CREATEDB` and not `SUPERUSER`:

```powershell
$env:SAILFOLD_TEST_DB = 'Host=127.0.0.1;Database=sailfold_test;Username=sailfold_test_runner;Password=replace_with_that_password'
```

```powershell
dotnet test Sailfold.slnx
```
