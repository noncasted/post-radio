// The separate service of the public site: its host alone in the process.
var app = Frontend.FrontendHost.Build(new WebApplicationOptions { Args = args });

app.Run();
