namespace ConGen.Breeding.EndPoints
{
    public static class BreedingEndpoints
    {
        public static void MapBreedingEndpoints(this IEndpointRouteBuilder app)
        {
            var breeding = new Dictionary<string, string>();

            // GET
            app.MapGet("/breeding/{id}", (string id) =>
            {
                return breeding.ContainsKey(id) ? Results.Ok(breeding[id]) : Results.NotFound();
            });

            // POST
            app.MapPost("/breeding", (string id, string method) =>
            {
                breeding[id] = method;
                return Results.Created($"/breeding/{id}", method);
            });

            // DELETE
            app.MapDelete("/breeding/{id}", (string id) =>
            {
                return breeding.Remove(id) ? Results.Ok() : Results.NotFound();
            });
        }
    }
}