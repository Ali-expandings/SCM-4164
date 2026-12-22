namespace SeatsService;

public record Course(string Id, int Capacity);

/// <summary>The seats held by one enrolment. Released stays true forever, so a second release is refused.</summary>
public record Reservation(string ResourceId, int Seats, bool Released);

public enum SeatError { InvalidRequest, UnknownResource, UnknownReservation, AlreadyExists, AlreadyReleased, NotEnoughSeats }

public class SeatException(SeatError error, string message) : Exception(message)
{
    public SeatError Error { get; } = error;
}

/// <summary>
/// All capacity data, in memory. Every method does its checks first and changes data last,
/// inside one lock, so a rejected request never changes anything.
/// </summary>
public class SeatStore
{
    private readonly object _lock = new();
    private readonly Dictionary<string, Course> _courses;
    private readonly Dictionary<string, Reservation> _reservations = [];

    public SeatStore(IEnumerable<Course> courses) => _courses = courses.ToDictionary(c => c.Id);

    public (int Capacity, int Remaining) GetAvailability(string resourceId)
    {
        lock (_lock)
            return (FindCourse(resourceId).Capacity, Remaining(resourceId));
    }

    public int Reserve(string reservationId, string resourceId, int seats)
    {
        lock (_lock)
        {
            RequireId(reservationId);
            RequireSeats(seats);
            FindCourse(resourceId);
            if (_reservations.ContainsKey(reservationId))
                throw new SeatException(SeatError.AlreadyExists, $"Reservation '{reservationId}' already exists.");
            RequireFree(resourceId, seats, Remaining(resourceId));

            _reservations[reservationId] = new Reservation(resourceId, seats, Released: false);
            return Remaining(resourceId);
        }
    }

    public (int Remaining, int PreviousRemaining) Adjust(string reservationId, string resourceId, int seats)
    {
        lock (_lock)
        {
            RequireSeats(seats);
            FindCourse(resourceId);
            var current = FindActive(reservationId);
            // If the course stays the same, the seats already held can be used again.
            var free = Remaining(resourceId) + (current.ResourceId == resourceId ? current.Seats : 0);
            RequireFree(resourceId, seats, free);

            _reservations[reservationId] = new Reservation(resourceId, seats, Released: false);
            return (Remaining(resourceId), Remaining(current.ResourceId));
        }
    }

    public int Release(string reservationId)
    {
        lock (_lock)
        {
            var current = FindActive(reservationId);

            _reservations[reservationId] = current with { Released = true };
            return Remaining(current.ResourceId);
        }
    }

    public void Reset()
    {
        lock (_lock)
            _reservations.Clear();
    }

    // Remaining is always calculated from the reservations, so it cannot drift away from them.
    private int Remaining(string resourceId) =>
        _courses[resourceId].Capacity
        - _reservations.Values.Where(r => r.ResourceId == resourceId && !r.Released).Sum(r => r.Seats);

    private Course FindCourse(string resourceId) =>
        _courses.TryGetValue(resourceId, out var course)
            ? course
            : throw new SeatException(SeatError.UnknownResource, $"Resource '{resourceId}' does not exist.");

    private Reservation FindActive(string reservationId)
    {
        if (!_reservations.TryGetValue(reservationId, out var reservation))
            throw new SeatException(SeatError.UnknownReservation, $"Reservation '{reservationId}' does not exist.");
        if (reservation.Released)
            throw new SeatException(SeatError.AlreadyReleased, $"Reservation '{reservationId}' was already released.");
        return reservation;
    }

    private static void RequireId(string reservationId)
    {
        if (string.IsNullOrWhiteSpace(reservationId))
            throw new SeatException(SeatError.InvalidRequest, "reservation_id is required.");
    }

    private static void RequireSeats(int seats)
    {
        if (seats < 1)
            throw new SeatException(SeatError.InvalidRequest, "seats must be at least 1.");
    }

    private static void RequireFree(string resourceId, int seats, int free)
    {
        if (seats > free)
            throw new SeatException(SeatError.NotEnoughSeats, $"Resource '{resourceId}' has {free} seats left, {seats} requested.");
    }
}
