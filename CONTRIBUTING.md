# Contributing

You need the .NET 10 SDK or later.

```bash
dotnet build
dotnet test
```

The tests also show in Visual Studio's Test Explorer. They never call Safaricom: requests go to a fake, and callbacks are posted to a real local server.

## Adding or fixing an API

1. Find the request and callback samples on the [Daraja portal](https://developer.safaricom.co.ke/apis).
2. Put the API in `src/MpesaSharp/Apis`. Keep Safaricom's spelling on the wire (`Occassion`, `RecieverIdentifierType`) and plain names in C#.
3. Choose the `CallKind`. If sending a request twice could charge or pay someone twice, it is `ChangesSomething`.
4. Add a check that compares the request with the portal's sample.
5. Update `docs/apis.md` and `docs/coverage.md`.

Seen something in the sandbox or in production that differs from the documentation? Please open an issue with the JSON, after removing names, phone numbers and credentials.

## Releasing

1. Set `Version` in `Directory.Build.props` and update `CHANGELOG.md`.
2. Commit, then push a tag such as `v0.1.0`. The release workflow checks that the tag and version match, runs the tests and publishes both packages.

This needs a one-time setup on nuget.org: under your user name, choose **Trusted Publishing** and add a policy with this repository's owner and name, the workflow file `release.yml` and the environment `nuget`. Then add a repository variable `NUGET_USER` with your nuget.org user name. No API key has to be stored.
