using oed_testdata.Server.Infrastructure.TestdataStore.Estate;

namespace oed_testdata.Server;

public static class ArvingExtensions
{
    public static ArvingSkifteattest GetArvingSkifteattestFromPart(Part part)
    {
        return part switch
        {
            ForetakPappPart foretakPappPart => new ForetakPappSkifteattest
            {
                OrganisasjonsNavn = foretakPappPart.OrganisasjonsNavn,
                PaatarGjeldsansvar = false
            },
            ForetakPart foretakPart => new ForetakSkifteattest
            {
                OrganisasjonsNummer = foretakPart.OrganisasjonsNummer!.Value,
                PaatarGjeldsansvar = false
            },
            PersonPappPart personPappPart => new PersonPappSkifteattest
            {
                DateOfBirth = personPappPart.DateOfBirth,
                Navn = personPappPart.Navn,
                PaatarGjeldsansvar = false
            },
            PersonPart personPart => new PersonSkifteattest
            {
                Nin = personPart.Nin,
                PaatarGjeldsansvar = personPart.Formuesfullmakt
            },
            _ => throw new ArgumentOutOfRangeException(nameof(part))
        };
    }

    /// <summary>
    /// Sets paatarGjeldsansvar to true for exactly the person heirs whose NIN is given, and false for everyone else.
    /// Heirs without a NIN (PersonPapp, Foretak, ForetakPapp) never accept debt.
    /// </summary>
    public static void SetDebtAcceptance(this IEnumerable<ArvingSkifteattest> arvinger, IEnumerable<string> heirsAcceptingDebt)
    {
        var nins = heirsAcceptingDebt.ToHashSet();
        foreach (var arving in arvinger)
        {
            arving.PaatarGjeldsansvar = arving is PersonSkifteattest person && nins.Contains(person.Nin);
        }
    }

    /// <summary>
    /// Flags exactly one person part as the recipient of the original probate certificate, clearing the flag on all other parts.
    /// </summary>
    public static void SetOriginalProbateRecipient(this IEnumerable<Part> parts, string recipientNin)
    {
        var partList = parts.ToList();
        foreach (var part in partList)
        {
            part.MottakerOriginalSkifteattest = false;
        }

        partList.OfType<PersonPart>().First(p => p.Nin == recipientNin).MottakerOriginalSkifteattest = true;
    }
}