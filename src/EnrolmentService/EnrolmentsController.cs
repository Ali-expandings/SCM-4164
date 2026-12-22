using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnrolmentService;

/// <summary>REST API. Every request needs a valid JWT; PUT, DELETE and reset also need the admin role.</summary>
[ApiController]
[Authorize]
[Route("api/enrolments")]
[Produces("application/json")]
[ProducesResponseType(typeof(void), 401)]
public class EnrolmentsController(EnrolmentManager manager) : ControllerBase
{
    /// <summary>Create an enrolment and reserve its seats.</summary>
    /// <response code="201">Created. The Location header has the new URL.</response>
    /// <response code="400">The JSON or a field is not valid.</response>
    /// <response code="404">The course does not exist.</response>
    /// <response code="409">The team is already enrolled on this course, or not enough seats are left.</response>
    /// <response code="422">More seats than one enrolment may have.</response>
    /// <response code="503">The Seats service is down. Nothing was saved.</response>
    [HttpPost]
    [ProducesResponseType<Enrolment>(201)]
    [ProducesResponseType<ErrorResponse>(400)]
    [ProducesResponseType<ErrorResponse>(404)]
    [ProducesResponseType<ErrorResponse>(409)]
    [ProducesResponseType<ErrorResponse>(422)]
    [ProducesResponseType<ErrorResponse>(503)]
    public async Task<IActionResult> Create(EnrolmentRequest request)
    {
        var enrolment = await manager.Create(request);
        return CreatedAtAction(nameof(Get), new { id = enrolment.Id }, enrolment);
    }

    /// <summary>Read one enrolment. A cancelled one is still readable.</summary>
    /// <response code="200">The enrolment.</response>
    /// <response code="404">No enrolment has this ID.</response>
    [HttpGet("{id}")]
    [ProducesResponseType<Enrolment>(200)]
    [ProducesResponseType<ErrorResponse>(404)]
    public Enrolment Get(string id) => manager.Get(id);

    /// <summary>Replace an enrolment: team, course and seats (admin only).</summary>
    /// <response code="200">Updated.</response>
    /// <response code="400">The JSON or a field is not valid.</response>
    /// <response code="403">The token is valid but not an admin token.</response>
    /// <response code="404">The enrolment or the course does not exist.</response>
    /// <response code="409">Already cancelled, team already on this course, or not enough seats.</response>
    /// <response code="422">More seats than one enrolment may have.</response>
    /// <response code="503">The Seats service is down. Nothing was changed.</response>
    [HttpPut("{id}")]
    [Authorize(Roles = "admin")]
    [ProducesResponseType<Enrolment>(200)]
    [ProducesResponseType<ErrorResponse>(400)]
    [ProducesResponseType(typeof(void), 403)]
    [ProducesResponseType<ErrorResponse>(404)]
    [ProducesResponseType<ErrorResponse>(409)]
    [ProducesResponseType<ErrorResponse>(422)]
    [ProducesResponseType<ErrorResponse>(503)]
    public Task<Enrolment> Update(string id, EnrolmentRequest request) => manager.Update(id, request);

    /// <summary>Cancel an enrolment and give its seats back (admin only).</summary>
    /// <response code="204">Cancelled.</response>
    /// <response code="403">The token is valid but not an admin token.</response>
    /// <response code="404">No enrolment has this ID.</response>
    /// <response code="409">Already cancelled. The seats are not released twice.</response>
    /// <response code="503">The Seats service is down. The enrolment is still active.</response>
    [HttpDelete("{id}")]
    [Authorize(Roles = "admin")]
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(void), 403)]
    [ProducesResponseType<ErrorResponse>(404)]
    [ProducesResponseType<ErrorResponse>(409)]
    [ProducesResponseType<ErrorResponse>(503)]
    public async Task<IActionResult> Cancel(string id)
    {
        await manager.Cancel(id);
        return NoContent();
    }

    /// <summary>Put both services back to the initial data (admin only).</summary>
    /// <response code="204">Reset done.</response>
    /// <response code="403">The token is valid but not an admin token.</response>
    /// <response code="503">The Seats service is down. Nothing was reset.</response>
    [HttpPost("/api/admin/reset")]
    [Authorize(Roles = "admin")]
    [ProducesResponseType(204)]
    [ProducesResponseType(typeof(void), 403)]
    [ProducesResponseType<ErrorResponse>(503)]
    public async Task<IActionResult> Reset()
    {
        await manager.Reset();
        return NoContent();
    }
}
