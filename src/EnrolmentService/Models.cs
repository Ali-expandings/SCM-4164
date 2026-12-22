using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace EnrolmentService;

[JsonConverter(typeof(JsonStringEnumConverter<EnrolmentStatus>))]
public enum EnrolmentStatus { Active, Cancelled }

/// <summary>Body of POST and PUT.</summary>
public class EnrolmentRequest
{
    /// <summary>Team that wants the seats: 2 to 20 letters, digits or hyphens.</summary>
    /// <example>TEAM-A</example>
    [Required, RegularExpression("^[A-Za-z0-9-]{2,20}$", ErrorMessage = "teamId must be 2 to 20 letters, digits or hyphens.")]
    public string TeamId { get; set; } = "";

    /// <summary>Course (resource) ID.</summary>
    /// <example>4164-R1</example>
    [Required]
    public string ResourceId { get; set; } = "";

    /// <summary>Number of seats, from 1 to the limit in assignment-config.json.</summary>
    /// <example>3</example>
    [Range(1, int.MaxValue, ErrorMessage = "seats must be at least 1.")]
    public int Seats { get; set; }
}

/// <summary>One enrolment (the transaction).</summary>
public class Enrolment
{
    /// <summary>Transaction ID created by the server.</summary>
    /// <example>ENR-5f0c2a9b</example>
    public required string Id { get; init; }

    /// <example>TEAM-A</example>
    public required string TeamId { get; init; }

    /// <example>4164-R1</example>
    public required string ResourceId { get; init; }

    /// <example>3</example>
    public required int Seats { get; init; }

    /// <example>Active</example>
    public required EnrolmentStatus Status { get; init; }
}

/// <summary>Body of every 4xx/5xx answer that has a body.</summary>
public class ErrorResponse
{
    /// <example>SEAT_LIMIT_EXCEEDED</example>
    public required string Code { get; init; }

    /// <example>An enrolment can have at most 5 seats.</example>
    public required string Message { get; init; }
}

/// <summary>Stops a request and tells the API which status code to answer with.</summary>
public class ApiException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
