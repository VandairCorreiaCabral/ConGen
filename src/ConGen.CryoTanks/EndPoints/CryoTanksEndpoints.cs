namespace ConGen.CryoTanks.EndPoints
{
    public static class CryoTanksEndpoints
    {
        public static void MapCryoTanksEndpoints(this IEndpointRouteBuilder app)
        {
            var cryoTanks = new Dictionary<string, string>();

            // GET - Recupera informações de um tanque
            app.MapGet("/cryotanks/{id}", (string id) =>
            {
                return cryoTanks.ContainsKey(id) ? Results.Ok(cryoTanks[id]) : Results.NotFound();
            });

            // POST - Registra um novo tanque
            app.MapPost("/cryotanks", (string id, string description) =>
            {
                cryoTanks[id] = description;
                return Results.Created($"/cryotanks/{id}", description);
            });

            // PUT - Atualiza informações de um tanque
            app.MapPut("/cryotanks/{id}", (string id, string description) =>
            {
                if (!cryoTanks.ContainsKey(id))
                    return Results.NotFound();

                cryoTanks[id] = description;
                return Results.Ok(description);
            });

            // DELETE - Remove um tanque
            app.MapDelete("/cryotanks/{id}", (string id) =>
            {
                return cryoTanks.Remove(id) ? Results.Ok() : Results.NotFound();
            });
        }
    }
}