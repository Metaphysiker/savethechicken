using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shared.Dtos.DtosImpl;
using WebApi.Database.Includes;
using WebApi.Factories;
using WebApi.Factories.FactoriesImpl;
using WebApi.Models.ModelsImpl;
using WebApi.Services.ServicesImpl;
using System.IO.Compression;
using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using CsvHelper.Configuration.Attributes;
using QuestPDF.Fluent;
using Shared.Classes;
using System.Text.Json;
namespace WebApi.Controllers.ControllersImpl
{
    [ApiController]
    [Route("api/[controller]")]
    public class SaveChickenActionController : ControllerBase, IModelController<SaveChickenActionDto, SaveChickenActionSearch>
    {
        private readonly GenericModelService<SaveChickenAction, SaveChickenActionSearch> _service;
        private readonly GenericModelService<SaveChickenRequest, SaveChickenRequestSearch> _saveChickenRequestService;
        private readonly GenericModelService<SaveChickenDriveRequest, SaveChickenDriveRequestSearch> _driverService;

        private readonly AutoMapperService _mapper;

        public SaveChickenActionController(GenericModelServiceFactory genericModelServiceFactory, AutoMapperService mapper)
        {
            _service = genericModelServiceFactory.Create<SaveChickenAction, SaveChickenActionSearch>();
            _saveChickenRequestService = genericModelServiceFactory.Create<SaveChickenRequest, SaveChickenRequestSearch>();
            _driverService = genericModelServiceFactory.Create<SaveChickenDriveRequest, SaveChickenDriveRequestSearch>();
            _mapper = mapper;
        }

        [HttpPost]
        public async Task<ActionResult<SaveChickenActionDto>> Create([FromBody] SaveChickenActionDto dto)
        {
            var model = _mapper.mapper.Map<SaveChickenAction>(dto);
            var result = await _service.Create(model);
            var resultDto = _mapper.mapper.Map<SaveChickenActionDto>(result);
            return CreatedAtAction(nameof(Read), new { id = resultDto.Id }, resultDto);
        }

        [Authorize(Roles = nameof(UserRole.Admin))]
        [HttpDelete("{id}")]
        public async Task<ActionResult> Delete(int id)
        {
            await _service.Delete(id);
            return NoContent();
        }

        [AllowAnonymous]
        [HttpGet("{id}")]
        public async Task<ActionResult<SaveChickenActionDto>> Read(int id)
        {
            var result = await _service.Read(id);
            if (result == null) return NotFound();
            var resultDto = _mapper.mapper.Map<SaveChickenActionDto>(result);
            return Ok(resultDto);
        }

        [AllowAnonymous]
        [HttpGet]
        public async Task<ActionResult<List<SaveChickenActionDto>>> ReadAll()
        {
            var result = await _service.ReadAll();
            var resultDto = _mapper.mapper.Map<List<SaveChickenActionDto>>(result);
            return Ok(resultDto);
        }

        [AllowAnonymous]
        [HttpPost("search")]
        public async Task<ActionResult<PaginationDto<SaveChickenActionDto>>> Search([FromBody] SaveChickenActionSearch search)
        {
            var result = await _service.Search(search, SaveChickenActionIncludes.Default);
            var resultDto = new PaginationDto<SaveChickenActionDto>
            {
                Data = _mapper.mapper.Map<List<SaveChickenActionDto>>(result.Data),
                Page = result.Page,
                PageSize = result.PageSize,
                TotalItems = result.TotalItems,
                TotalPages = result.TotalPages
            };
            return Ok(resultDto);
        }

        [Authorize(Roles = nameof(UserRole.Admin))]
        [HttpPut]
        public async Task<ActionResult<SaveChickenActionDto>> Update([FromBody] SaveChickenActionDto dto)
        {
            var model = _mapper.mapper.Map<SaveChickenAction>(dto);
            var result = await _service.Update(model);
            var resultDto = _mapper.mapper.Map<SaveChickenActionDto>(result);
            return Ok(resultDto);
        }

        [HttpGet("{id}/chicken-agreements")]
        public async Task<IActionResult> ChickenAgreement(int id)
        {
            var saveChickenAction = await _service.Read(id);
            if (saveChickenAction == null) return NotFound();

            var dateForSaveChickenAgreement =
                SaveChickenAgreementHelper.GetAgreementDate(saveChickenAction.Dates);

            var search = new SaveChickenRequestSearch
            {
                SaveChickenActionIds = [id],
                PageSize = 2000

            };
            var saveChickenRequests = await _saveChickenRequestService.Search(search, SaveChickenRequestIncludes.Default);

            if (!saveChickenRequests.Data.Any())
                return NotFound("No requests found for this action.");

            using var memoryStream = new MemoryStream();

            using (var zip = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
            {
                foreach (var request in saveChickenRequests.Data)
                {

                    var firstName = request.Person?.Contact?.FirstName?.Trim();
                    var lastName = request.Person?.Contact?.LastName?.Trim();
                    var overnemerName = string.Join("_", new[] { firstName, lastName }
                        .Where(s => !string.IsNullOrWhiteSpace(s)));

                    var model = new ChickenHandoverModel
                    {
                        ChickenCount = request.NumberOfChickensToBeSaved,
                        RoosterCount = request.NumberOfRoostersToBeSaved,
                        OvernehmerName = SaveChickenAgreementHelper.GetOvernehmerName(request),
                        Date = dateForSaveChickenAgreement

                    };

                    // 1. Generate PDF bytes (YOU replace this)
                    byte[] pdfBytes = new ChickenHandoverDocument(model).GeneratePdf();

                    // 2. Create ZIP entry
                    var fileName = $"{model.OvernehmerName}_{request.Id}.pdf";

                    var entry = zip.CreateEntry(fileName, CompressionLevel.Optimal);

                    using var entryStream = entry.Open();
                    using var pdfStream = new MemoryStream(pdfBytes);

                    await pdfStream.CopyToAsync(entryStream);
                }
            }

            memoryStream.Position = 0;
            var bytes = memoryStream.ToArray();
            return File(bytes, "application/zip", "Abgabevereinbarungen.zip");
        }


        [HttpGet("{id}/meeting-locations-pdf")]
        public async Task<IActionResult> MeetingLocationsPdf(int id)
        {
            var saveChickenAction = await _service.Read(id);
            if (saveChickenAction == null) return NotFound();

            if (string.IsNullOrWhiteSpace(saveChickenAction.DriverRoutePlansJson))
                return NotFound("No saved route plans data found.");

            SavedRequestAssignmentsData? savedData;
            try
            {
                savedData = JsonSerializer.Deserialize<SavedRequestAssignmentsData>(saveChickenAction.DriverRoutePlansJson);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading saved assignments: {ex.Message}");
                return BadRequest("Could not parse saved route plan data.");
            }

            if (savedData == null || savedData.MeetingLocations == null || savedData.Assignments == null)
                return NotFound("No saved assignments data found.");

            var meetingLocations = savedData.MeetingLocations;
            var assignments = savedData.Assignments;

            var search = new SaveChickenRequestSearch
            {
                SaveChickenActionIds = [id],
                PageSize = 2000
            };
            var saveChickenRequests = await _saveChickenRequestService.Search(search, SaveChickenRequestIncludes.Default);

            if (!saveChickenRequests.Data.Any())
                return NotFound("No requests found for this action.");

            var requestNamesById = saveChickenRequests.Data.ToDictionary(
                r => r.Id,
                r => $"{r.Person?.Contact?.FirstName} {r.Person?.Contact?.LastName}".Trim());

            // requestId -> (locationId, order), mirrors the Blazor component's assignment lookup
            var assignmentsByRequestId = assignments
                .GroupBy(a => a.RequestId)
                .ToDictionary(g => g.Key, g => g.First());

            var model = new MeetingLocationScheduleModel();

            var dayGroups = meetingLocations
                .GroupBy(l => l.DateTime.Date)
                .OrderBy(g => g.Key);

            var saveChickenRequestsById = saveChickenRequests.Data.ToDictionary(r => r.Id);


            foreach (var dayGroup in dayGroups)
            {
                var dayEntry = new MeetingLocationScheduleDayGroup { Date = dayGroup.Key };
                var orderedLocations = dayGroup.OrderBy(l => l.DateTime).ToList();

                for (int i = 0; i < orderedLocations.Count; i++)
                {
                    var location = orderedLocations[i];

                    var assignedRequests = assignmentsByRequestId.Values
                        .Where(a => a.MeetingLocationId == location.Id)
                        .OrderBy(a => a.Order)
                        .Select(a =>
                        {
                            saveChickenRequestsById.TryGetValue(a.RequestId, out var request);
                            return new AssignedRequestEntry
                            {
                                ChickenCount = request?.NumberOfChickensToBeSaved ?? 0,
                                RoosterCount = request?.NumberOfRoostersToBeSaved ?? 0,
                                Name = $"{request?.Person?.Contact?.FirstName} {request?.Person?.Contact?.LastName}".Trim(),
                                Phone = request?.Person?.Contact?.PhoneNumber ?? "",
                                Message = request?.Message ?? ""
                            };
                        })
                        .ToList();

                    dayEntry.Locations.Add(new MeetingLocationScheduleEntry
                    {
                        SequenceInDay = i + 1,
                        Name = location.Name,
                        DateTime = location.DateTime,
                        AssignedRequests = assignedRequests
                    });
                }

                model.Days.Add(dayEntry);
            }

            byte[] pdfBytes = new MeetingLocationScheduleDocument(model).GeneratePdf();

            return File(pdfBytes, "application/pdf", "Treffpunkte.pdf");
        }

        [HttpGet("{id}/driver-route-plans-pdf")]
        public async Task<IActionResult> DriverRoutePlansPdf(int id)
        {
            var saveChickenAction = await _service.Read(id);
            if (saveChickenAction == null) return NotFound();

            if (string.IsNullOrWhiteSpace(saveChickenAction.DriverRoutePlansJson))
                return NotFound("No saved route plans data found.");

            SavedRequestAssignmentsData? savedData;
            try
            {
                savedData = JsonSerializer.Deserialize<SavedRequestAssignmentsData>(saveChickenAction.DriverRoutePlansJson);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading saved assignments: {ex.Message}");
                return BadRequest("Could not parse saved route plan data.");
            }

            if (savedData == null || savedData.MeetingLocations == null || savedData.Assignments == null)
                return NotFound("No saved assignments data found.");

            var meetingLocations = savedData.MeetingLocations;
            var assignments = savedData.Assignments;

            var search = new SaveChickenRequestSearch
            {
                SaveChickenActionIds = [id],
                PageSize = 2000
            };
            var saveChickenRequests = await _saveChickenRequestService.Search(search, SaveChickenRequestIncludes.Default);

            if (!saveChickenRequests.Data.Any())
                return NotFound("No requests found for this action.");

            var driverSearch = new SaveChickenDriveRequestSearch
            {
                SaveChickenActionIds = [id],
                PageSize = 2000
            };
            var drivers = await _driverService.Search(driverSearch, SaveChickenDriveRequestIncludes.Default);

            var saveChickenRequestsById = saveChickenRequests.Data.ToDictionary(r => r.Id);

            // requestId -> (locationId, order), mirrors the Blazor component's assignment lookup
            var assignmentsByRequestId = assignments
                .GroupBy(a => a.RequestId)
                .ToDictionary(g => g.Key, g => g.First());

            var modelsByDriverId = new Dictionary<int, DriverRoutePlanModel>();

            foreach (var location in meetingLocations.OrderBy(l => l.DateTime))
            {
                var assignedRequests = assignmentsByRequestId.Values
                    .Where(a => a.MeetingLocationId == location.Id)
                    .OrderBy(a => a.Order)
                    .Select(a =>
                    {
                        saveChickenRequestsById.TryGetValue(a.RequestId, out var request);
                        return new AssignedRequestEntry
                        {
                            ChickenCount = request?.NumberOfChickensToBeSaved ?? 0,
                            RoosterCount = request?.NumberOfRoostersToBeSaved ?? 0,
                            Name = $"{request?.Person?.Contact?.FirstName} {request?.Person?.Contact?.LastName}".Trim(),
                            Phone = request?.Person?.Contact?.PhoneNumber ?? "",
                            Message = request?.Message ?? ""
                        };
                    })
                    .ToList();

                foreach (var driverId in location.DriverIds)
                {
                    if (!modelsByDriverId.TryGetValue(driverId, out var driverModel))
                    {
                        driverModel = new DriverRoutePlanModel();
                        modelsByDriverId[driverId] = driverModel;
                    }

                    var dayEntry = driverModel.Days.FirstOrDefault(d => d.Date == location.DateTime.Date);
                    if (dayEntry == null)
                    {
                        dayEntry = new MeetingLocationScheduleDayGroup { Date = location.DateTime.Date };
                        driverModel.Days.Add(dayEntry);
                    }

                    var sequenceInDay = dayEntry.Locations.Count + 1;
                    dayEntry.Locations.Add(new MeetingLocationScheduleEntry
                    {
                        SequenceInDay = sequenceInDay,
                        Name = location.Name,
                        DateTime = location.DateTime,
                        AssignedRequests = assignedRequests
                    });
                }
            }

            if (modelsByDriverId.Count == 0)
                return NotFound("No drivers assigned to meeting locations.");

            using var memoryStream = new MemoryStream();

            using (var zip = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
            {
                foreach (var (driverId, driverModel) in modelsByDriverId)
                {
                    var driver = drivers.Data.FirstOrDefault(d => d.Id == driverId);
                    driverModel.DriverName = driver == null
                        ? $"Fahrer {driverId}"
                        : $"{driver.Person?.Contact?.FirstName} {driver.Person?.Contact?.LastName}".Trim();

                    byte[] pdfBytes = new DriverRoutePlanDocument(driverModel).GeneratePdf();

                    var fileName = $"{driverModel.DriverName}_{driverId}.pdf";
                    foreach (var c in Path.GetInvalidFileNameChars())
                    {
                        fileName = fileName.Replace(c, '_');
                    }

                    var entry = zip.CreateEntry(fileName, CompressionLevel.Optimal);
                    using var entryStream = entry.Open();
                    using var pdfStream = new MemoryStream(pdfBytes);
                    await pdfStream.CopyToAsync(entryStream);
                }
            }

            memoryStream.Position = 0;
            var bytes = memoryStream.ToArray();
            return File(bytes, "application/zip", "Treffpunkte-Fahrer.zip");
        }

        [HttpGet("{id}/driver-route-plans-csv")]
        public async Task<IActionResult> DriverRoutePlansCsv(int id)
        {
            var saveChickenAction = await _service.Read(id);
            if (saveChickenAction == null) return NotFound();

            if (string.IsNullOrWhiteSpace(saveChickenAction.DriverRoutePlansJson))
                return NotFound("No saved route plans data found.");

            SavedRequestAssignmentsData? savedData;
            try
            {
                savedData = JsonSerializer.Deserialize<SavedRequestAssignmentsData>(saveChickenAction.DriverRoutePlansJson);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading saved assignments: {ex.Message}");
                return BadRequest("Could not parse saved route plan data.");
            }

            if (savedData == null || savedData.MeetingLocations == null || savedData.Assignments == null)
                return NotFound("No saved assignments data found.");

            var meetingLocations = savedData.MeetingLocations;
            var assignments = savedData.Assignments;

            var search = new SaveChickenRequestSearch
            {
                SaveChickenActionIds = [id],
                PageSize = 2000
            };
            var saveChickenRequests = await _saveChickenRequestService.Search(search, SaveChickenRequestIncludes.Default);

            if (!saveChickenRequests.Data.Any())
                return NotFound("No requests found for this action.");

            var driverSearch = new SaveChickenDriveRequestSearch
            {
                SaveChickenActionIds = [id],
                PageSize = 2000
            };
            var drivers = await _driverService.Search(driverSearch, SaveChickenDriveRequestIncludes.Default);

            var saveChickenRequestsById = saveChickenRequests.Data.ToDictionary(r => r.Id);

            var driverNamesById = drivers.Data.ToDictionary(
                d => d.Id,
                d => $"{d.Person?.Contact?.FirstName} {d.Person?.Contact?.LastName}".Trim());

            // requestId -> (locationId, order), mirrors the Blazor component's assignment lookup
            var assignmentsByRequestId = assignments
                .GroupBy(a => a.RequestId)
                .ToDictionary(g => g.Key, g => g.First());

            var rowsByDriverId = new Dictionary<int, List<DriverRoutePlanCsvRecord>>();
            var allRows = new List<DriverRoutePlanCsvRecord>();

            foreach (var location in meetingLocations.OrderBy(l => l.DateTime))
            {
                var assignedRequests = assignmentsByRequestId.Values
                    .Where(a => a.MeetingLocationId == location.Id)
                    .OrderBy(a => a.Order)
                    .Select(a =>
                    {
                        saveChickenRequestsById.TryGetValue(a.RequestId, out var request);
                        return new AssignedRequestEntry
                        {
                            ChickenCount = request?.NumberOfChickensToBeSaved ?? 0,
                            RoosterCount = request?.NumberOfRoostersToBeSaved ?? 0,
                            Name = $"{request?.Person?.Contact?.FirstName} {request?.Person?.Contact?.LastName}".Trim(),
                            Phone = request?.Person?.Contact?.PhoneNumber ?? "",
                            Message = request?.Message ?? ""
                        };
                    })
                    .ToList();

                foreach (var driverId in location.DriverIds)
                {
                    var driverName = driverNamesById.TryGetValue(driverId, out var name)
                        ? name
                        : $"Fahrer {driverId}";

                    if (!rowsByDriverId.TryGetValue(driverId, out var rows))
                    {
                        rows = new List<DriverRoutePlanCsvRecord>();
                        rowsByDriverId[driverId] = rows;
                    }

                    var dateText = location.DateTime.ToString("dd.MM.yyyy");
                    var sequenceInDay = rows
                        .Where(r => r.Date == dateText)
                        .Select(r => r.SequenceInDay)
                        .DefaultIfEmpty(0)
                        .Max() + 1;

                    if (assignedRequests.Count == 0)
                    {
                        AddDriverRoutePlanCsvRow(rows, allRows, driverName, dateText,
                            location.DateTime, sequenceInDay, location.Name,
                            0, 0, "", "", "");
                    }
                    else
                    {
                        foreach (var request in assignedRequests)
                        {
                            AddDriverRoutePlanCsvRow(rows, allRows, driverName, dateText,
                                location.DateTime, sequenceInDay, location.Name,
                                request.ChickenCount, request.RoosterCount,
                                request.Name, request.Phone, request.Message);
                        }
                    }
                }
            }

            if (rowsByDriverId.Count == 0)
                return NotFound("No drivers assigned to meeting locations.");

            using var memoryStream = new MemoryStream();

            using (var zip = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
            {
                foreach (var (driverId, rows) in rowsByDriverId)
                {
                    var fileName = driverNamesById.TryGetValue(driverId, out var driverName)
                        ? $"{driverName}_{driverId}.csv"
                        : $"Fahrer_{driverId}.csv";
                    foreach (var c in Path.GetInvalidFileNameChars())
                    {
                        fileName = fileName.Replace(c, '_');
                    }

                    var entry = zip.CreateEntry(fileName, CompressionLevel.Optimal);
                    using var entryStream = entry.Open();
                    var csvBytes = WriteDriverRoutePlanCsv(rows);
                    await entryStream.WriteAsync(csvBytes);
                }

                var allEntry = zip.CreateEntry("Alle-Daten.csv", CompressionLevel.Optimal);
                using var allEntryStream = allEntry.Open();
                var allCsvBytes = WriteDriverRoutePlanCsv(allRows);
                await allEntryStream.WriteAsync(allCsvBytes);
            }

            memoryStream.Position = 0;
            var bytes = memoryStream.ToArray();
            return File(bytes, "application/zip", "Treffpunkte-Fahrer-CSV.zip");
        }

        private static void AddDriverRoutePlanCsvRow(
            List<DriverRoutePlanCsvRecord> driverRows,
            List<DriverRoutePlanCsvRecord> allRows,
            string driverName,
            string dateText,
            DateTime locationDateTime,
            int sequenceInDay,
            string meetingLocationName,
            int chickenCount,
            int roosterCount,
            string requestName,
            string phone,
            string message)
        {
            var row = new DriverRoutePlanCsvRecord
            {
                DriverName = driverName,
                Date = dateText,
                Time = locationDateTime.ToString("HH:mm"),
                SequenceInDay = sequenceInDay,
                MeetingLocation = meetingLocationName,
                ChickenCount = chickenCount,
                RoosterCount = roosterCount,
                RequestName = requestName,
                Phone = phone,
                Message = message
            };

            driverRows.Add(row);
            allRows.Add(row);
        }

        private static byte[] WriteDriverRoutePlanCsv(IEnumerable<DriverRoutePlanCsvRecord> records)
        {
            var config = new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                Delimiter = ";"
            };

            using var memoryStream = new MemoryStream();
            using (var writer = new StreamWriter(memoryStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true))
            using (var csv = new CsvWriter(writer, config))
            {
                csv.WriteRecords(records);
            }

            return memoryStream.ToArray();
        }

        private sealed class DriverRoutePlanCsvRecord
        {
            [Name("Fahrer")]
            public string DriverName { get; set; } = "";

            [Name("Datum")]
            public string Date { get; set; } = "";

            [Name("Uhrzeit")]
            public string Time { get; set; } = "";

            [Name("Reihenfolge")]
            public int SequenceInDay { get; set; }

            [Name("Treffpunkt")]
            public string MeetingLocation { get; set; } = "";

            [Name("Hühner")]
            public int ChickenCount { get; set; }

            [Name("Hähne")]
            public int RoosterCount { get; set; }

            [Name("Name")]
            public string RequestName { get; set; } = "";

            [Name("Telefon")]
            public string Phone { get; set; } = "";

            [Name("Nachricht")]
            public string Message { get; set; } = "";
        }
    }
}
