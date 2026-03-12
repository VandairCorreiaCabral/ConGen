namespace ConGen.Identity.EndPoints
{
    public static class IdentityEndpoints
    {
        public static void MapIdentityEndpoints(this IEndpointRouteBuilder app)
        {
            var users = new Dictionary<string, string>();

            // Registro de usuário
            app.MapPost("/identity/register", (string id, string password) =>
            {
                users[id] = password;
                return Results.Created($"/identity/{id}", id);
            });

            // Login de usuário
            app.MapPost("/identity/login", (string id, string password) =>
            {
                if (users.ContainsKey(id) && users[id] == password)
                {
                    // Aqui você geraria um JWT real
                    var fakeToken = $"fake-jwt-token-for-{id}";
                    return Results.Ok(new { token = fakeToken });
                }
                return Results.Unauthorized();
            });

            // Exclusão de usuário
            app.MapDelete("/identity/{id}", (string id) =>
            {
                return users.Remove(id) ? Results.Ok() : Results.NotFound();
            });
        }
    }
}