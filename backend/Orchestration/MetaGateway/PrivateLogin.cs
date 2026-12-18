namespace MetaGateway;

internal static class PrivateLogin
{
    public static IResult Page(bool invalid = false)
    {
        var error = invalid ? """<p role="alert">Неверный ключ</p>""" : "";
        return Results.Content($$"""
            <!doctype html>
            <html lang="ru">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1" />
                <title>Вход — Post Radio</title>
                <link rel="icon" href="data:," />
                <style>
                    :root { color-scheme: dark; font: 1rem system-ui, sans-serif; color: #faf8f3; }
                    body { margin: 0; min-height: 100vh; min-height: 100dvh; display: grid; place-items: center;
                           background: radial-gradient(ellipse at 38% 27%, #263830, transparent 62%), #0c0e0d; }
                    form { display: grid; gap: .9rem; box-sizing: border-box; width: min(23rem, 100% - 2rem);
                           background: #141715de; border: 1px solid #ffffff26; border-radius: 1.1rem; padding: 2rem; }
                    h1 { font-size: .85rem; letter-spacing: .16em; text-transform: uppercase; margin: 0 auto 1rem; }
                    input, button { font: inherit; padding: .8rem 1rem; border-radius: .65rem; }
                    input { min-width: 0; background: #101210; border: 1px solid #ffffff40; }
                    button { background: #64e790; color: #0c2514; font-weight: 650; border: 0; cursor: pointer; }
                    :focus-visible { outline: 2px solid #f1e7d5; outline-offset: 3px; }
                    p { color: #ffaba5; margin: 0; }
                </style>
            </head>
            <body>
                <form method="post" action="/login" autocomplete="off">
                    <h1>Post Radio</h1>
                    <label for="key">Ключ доступа</label>
                    <input type="password" id="key" name="key" required autofocus autocomplete="off" />
                    {{error}}
                    <button type="submit">Войти</button>
                </form>
            </body>
            </html>
            """, "text/html; charset=utf-8", statusCode: invalid ? StatusCodes.Status401Unauthorized : StatusCodes.Status200OK);
    }
}
