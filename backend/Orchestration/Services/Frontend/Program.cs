using Frontend;

var app = FrontendHost.Build(new WebApplicationOptions
{
    Args = args,
    ApplicationName = typeof(FrontendHost).Assembly.GetName().Name
});

app.Run();
