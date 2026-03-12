namespace ConGen.Users.EndPoints
{
    public static class UsersEndpoints
    {
        public static void MapUsersEndpoints(this IEndpointRouteBuilder app)
        {
            var users = new Dictionary<string, string>();

            // GET
            app.MapGet("/users/{id}", (string id) =>
            {
                return users.ContainsKey(id) ? Results.Ok(users[id]) : Results.NotFound();
            });

            // POST
            app.MapPost("/users", (string id, string name) =>
            {
                users[id] = name;
                return Results.Created($"/users/{id}", name);
            });

            // DELETE
            app.MapDelete("/users/{id}", (string id) =>
            {
                return users.Remove(id) ? Results.Ok() : Results.NotFound();
            });
        }
    }
}