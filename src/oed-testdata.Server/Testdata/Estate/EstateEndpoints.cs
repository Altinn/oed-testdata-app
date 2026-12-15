using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using oed_testdata.Server.Infrastructure.OedEvents;
using oed_testdata.Server.Infrastructure.TestdataStore.Estate;
using oed_testdata.Server.Services;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace oed_testdata.Server.Testdata.Estate
{
    public static class EstateEndpoints
    {
        public static void MapEstateEndpoints(this WebApplication app, IWebHostEnvironment environment)
        {
            app
                .MapGroup("/api/testdata/estate")
                .MapEndpoints(environment)
                .RequireAuthorization();
        }

        private static RouteGroupBuilder MapEndpoints(this RouteGroupBuilder group, IWebHostEnvironment environment)
        {
            group.MapGet("/", GetAll);
            group.MapGet("/{estateSsn}", GetSingleByEstateSsn);
            group.MapPost("/", CreateOrRecreateEstate);
            if (environment.IsDevelopment())
            {
                group.MapPost("/add", AddNewEstate);
            }
            group.MapPatch("/{estateSsn}", PatchEstate);

            return group;
        }

        private static async Task<Ok<IEnumerable<EstateDto>>> GetAll(IEstateStore store)
        {
            var data = await store.ListAll();
            return TypedResults.Ok(data.Select(EstateMapper.Map));
        }

        private static async Task<Ok<EstateDto>> GetSingleByEstateSsn(IEstateStore store, string estateSsn)
        {
            var data = await store.GetByEstateSsn(estateSsn);
            return TypedResults.Ok(EstateMapper.Map(data!));
        }

        private static async Task<IResult> CreateOrRecreateEstate(
            IEstateService estateService,
            ILoggerFactory loggerFactory,
            [FromBody] CreateOrUpdateEstateRequest request)
        {
            var logger = loggerFactory.CreateLogger(typeof(EstateEndpoints));

            if (string.IsNullOrWhiteSpace(request.EstateSsn))
                return TypedResults.BadRequest();

            try
            {
                var estate = await estateService.CreateOrRecreateEstate(request.EstateSsn, request.TilgangsdatoDigitaltDodsbo);
                if (estate is null)
                {
                    return TypedResults.BadRequest();
                }

                return TypedResults.Ok(EstateMapper.Map(estate));
            }
            catch (Exception e)
            {
                logger.LogError(e, "Ooops!");
                return TypedResults.BadRequest();
            }
        }

        private static async Task<IResult> PatchEstate(
            IEstateStore store,
            ILoggerFactory loggerFactory,
            IOedClient oedClient,
            [FromRoute] string estateSsn,
            [FromBody] PatchEstateRequest request)
        {
            var logger = loggerFactory.CreateLogger(typeof(EstateEndpoints));

            if (string.IsNullOrWhiteSpace(estateSsn) ||
                string.IsNullOrWhiteSpace(request.EstateSsn) ||
                estateSsn != request.EstateSsn)
            {
                return TypedResults.BadRequest();
            }

            try
            {
                var estate = await store.GetByEstateSsn(request.EstateSsn);
                var data = estate!.Data;
                var daCase = data.DaCaseList.Single();

                // Validate before changing anything, so an invalid request leaves the estate untouched
                var validationError = ValidatePrivateProbateSelection(daCase, request);
                if (validationError is not null)
                {
                    logger.LogWarning("Invalid patch request for estate: {Error}", validationError);
                    return TypedResults.BadRequest(validationError);
                }

                if (request.Status is not null)
                {
                    daCase.Status = request.Status.ToString()!;
                }

                if (request.ResultatType is not null)
                {
                    ApplyResultatType(
                        daCase,
                        request.ResultatType,
                        request.HeirsAcceptingDebt?.ToArray(),
                        request.OriginalProbateRecipient);
                }

                if (request.TilgangsdatoDigitaltDodsbo is not null)
                {
                    data.UpdateTilgangsdato(request.TilgangsdatoDigitaltDodsbo);
                }

                if (request.Heirs is not null)
                {
                    ApplyHeirs(daCase, request.Heirs);
                }

                data.UpdateTimestamps(DateTimeOffset.Now);
                await oedClient.PostDaEvent(data);

                return TypedResults.Ok(EstateMapper.Map(estate));
            }
            catch (Exception e)
            {
                logger.LogError(e, "Ooops!");
                return TypedResults.BadRequest();
            }
        }

        private static bool IsPrivatSkifte(string? resultatType) =>
            resultatType is not null && resultatType.StartsWith("PRIVAT_SKIFTE");

        private static string? ValidatePrivateProbateSelection(DaCase daCase, PatchEstateRequest request)
        {
            var heirsAcceptingDebt = request.HeirsAcceptingDebt?.ToArray();
            var recipient = request.OriginalProbateRecipient;

            if (heirsAcceptingDebt is null && recipient is null)
                return null;

            if (!IsPrivatSkifte(request.ResultatType))
                return "heirsAcceptingDebt and originalProbateRecipient can only be used with a PRIVAT_SKIFTE resultatType";

            if (heirsAcceptingDebt is null)
                return "originalProbateRecipient requires heirsAcceptingDebt";

            if (heirsAcceptingDebt.Length == 0)
                return "At least one heir must accept debt";

            var personNins = daCase.Parter.OfType<PersonPart>().Select(p => p.Nin).ToHashSet();
            if (heirsAcceptingDebt.Any(nin => !personNins.Contains(nin)))
                return "heirsAcceptingDebt contains a NIN that is not a person heir in the estate";

            if (recipient is not null && !heirsAcceptingDebt.Contains(recipient))
                return "originalProbateRecipient must be one of heirsAcceptingDebt";

            return null;
        }

        private static void ApplyResultatType(
            DaCase daCase,
            string resultatType,
            string[]? heirsAcceptingDebt,
            string? originalProbateRecipient)
        {
            daCase.Status = "FERDIGBEHANDLET";
            daCase.ResultatType = resultatType;

            // NB! Skifteattest vil KUN bli populert med data fra DA for privat skifte, for alle andre skifteformer vil denne være null
            if (IsPrivatSkifte(resultatType))
            {
                var arvinger = daCase.Parter
                    .Select(ArvingExtensions.GetArvingSkifteattestFromPart)
                    .ToArray();

                // Without an explicit selection, formuesfullmakt decides debt (set by GetArvingSkifteattestFromPart)
                if (heirsAcceptingDebt is not null)
                {
                    arvinger.SetDebtAcceptance(heirsAcceptingDebt);
                }

                daCase.Skifteattest = new Skifteattest
                {
                    Resultat = resultatType,
                    Arvinger = arvinger
                };

                // Without an explicit selection, the first person heir receives the original certificate
                var recipientNin = originalProbateRecipient
                    ?? heirsAcceptingDebt?.First()
                    ?? daCase.Parter.OfType<PersonPart>().First().Nin;
                daCase.Parter.SetOriginalProbateRecipient(recipientNin);
            }
            else
            {
                daCase.Skifteattest = null;
            }
        }

        private static void ApplyHeirs(DaCase daCase, IEnumerable<PatchEstateHeirRequest> heirs)
        {
            foreach (var heirFromRequest in heirs)
            {
                var part = daCase.Parter.OfType<PersonPart>().SingleOrDefault(p => p.Nin == heirFromRequest.Nin);
                if (part is null) continue;

                if (heirFromRequest.PowerOfAttorney.HasValue)
                {
                    part.Formuesfullmakt = heirFromRequest.PowerOfAttorney.Value;
                }
            }
        }

        private static async Task<IResult> AddNewEstate(
            IEstateStore store,
            ILoggerFactory loggerFactory,
            [FromBody] AddNewEstate payload)
        {
            var logger = loggerFactory.CreateLogger(typeof(EstateEndpoints));
            if (string.IsNullOrWhiteSpace(payload.EstateSsn))
                return TypedResults.BadRequest();

            var allEstates = await store.ListAll();
            var allDeceasedNins = allEstates.Select(e => e.EstateSsn).ToList();
            if (allDeceasedNins.Contains(payload.EstateSsn))
            {
                logger.LogWarning("Estate with ssn {EstateSsn} already exists", payload.EstateSsn);
                return TypedResults.Conflict();
            }

            var daEventGuid = Guid.NewGuid();
            var daEvent = new DaEvent
            {
                Id = daEventGuid.ToString(),
                Specversion = "1.0",
                Source = "https://domstol.no",
                Type = "DODSFALLSAK-STATUS_OPPDATERT",
                DataContentType = "application/json",
                Time = DateTimeOffset.Now,
                Data = new Data
                {
                    Id = $"https://hendelsesliste.test.domstol.no/api/objects/{daEventGuid}"
                }
            };
            var estateMetadata = new EstateMetadata
            {
                Persons = payload.Parts.Select(EstateMapper.MapMetadata).ToList(),
                Tags = payload.Tags ?? []
            };
            var daData = new DaData
            {
                DaEventList =
                [
                    [
                        daEvent
                    ]
                ],
                DaCaseList =
                [
                    new DaCase
                    {
                        DeadlineDate = DateTimeOffset.UtcNow.AddDays(60),
                        ReceivedDate = DateTimeOffset.UtcNow,
                        SakId = daEventGuid.ToString(),
                        Saksnummer = "25-000011DFA-TOSL/07",
                        Avdode = payload.EstateSsn,
                        Embete = "Oslo tingrett",
                        Status = "MOTTATT",
                        Parter = payload.Parts.ToArray(),
                    }
                ]
            };
            
            foreach (var part in daData.DaCaseList[0].Parter)
            {
                part.AdditionalProperties.Clear();
            }

            var estate = new EstateData
            {
                EstateName = payload.DeceasedName,
                EstateSsn = payload.EstateSsn,
                Data = daData,
                Metadata = estateMetadata
            };

            await store.Create(estate);
            var createdEstate = await store.GetByEstateSsn(payload.EstateSsn);
            return TypedResults.Ok(EstateMapper.Map(createdEstate!));
        }
    }

    public class CreateOrUpdateEstateRequest
    {
        public required string EstateSsn { get; init; }
        public DateTimeOffset? TilgangsdatoDigitaltDodsbo { get; init; }
    }

    public class AddNewEstate
    {
        public required string EstateSsn { get; init; }

        public required string DeceasedName { get; init; }

        public List<Part> Parts { get; init; } = [];

        public List<string>? Tags { get; init; }
    }

    [SuppressMessage("ReSharper", "InconsistentNaming")]
    public enum EstateStatus
    {
        MOTTATT = 0,
        FERDIGBEHANDLET = 1,
        FEILFORT = 2,
    }

    public class PatchEstateRequest
    {
        public required string EstateSsn { get; init; }

        [JsonConverter(typeof(JsonStringEnumConverter<EstateStatus>))]
        public EstateStatus? Status { get; init; }

        public string? ResultatType { get; set; }

        [JsonPropertyName("tilgangsdatoDigitaltDodsbo")]
        public DateTimeOffset? TilgangsdatoDigitaltDodsbo { get; set; }

        public IEnumerable<PatchEstateHeirRequest>? Heirs { get; init; }

        /// <summary>
        /// NINs of the person heirs accepting debt on a private probate certificate. Only valid with a PRIVAT_SKIFTE resultatType.
        /// </summary>
        [JsonPropertyName("heirsAcceptingDebt")]
        public IEnumerable<string>? HeirsAcceptingDebt { get; init; }

        /// <summary>
        /// NIN of the heir receiving the original probate certificate. Must be one of <see cref="HeirsAcceptingDebt"/>.
        /// </summary>
        [JsonPropertyName("originalProbateRecipient")]
        public string? OriginalProbateRecipient { get; init; }

    }

    public class PatchEstateHeirRequest
    {
        public required string Nin { get; init; }
        public bool? PowerOfAttorney { get; init; }
    }
}
