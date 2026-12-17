namespace Amusing.Models;

public class EmailAddressesModel
{
    public int PersonId { get; set; }
    public int GroupId { get; set; }
    public string? Groep { get; set; }
    public string? Naam { get; set; }
    public string? Email { get; set; }
    public string? Land { get; set; }
    public string? Ontbreekt { get; set; }
}
