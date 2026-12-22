using System.Runtime.Serialization;
using CoreWCF;

namespace EnrolmentService;

/// <summary>SOAP 1.1 contract. The WSDL is generated from it: /soap/availability?wsdl</summary>
[ServiceContract(Name = "SeatAvailability", Namespace = SoapNames.Namespace)]
public interface ISeatAvailability
{
    [OperationContract]
    [FaultContract(typeof(AvailabilityFault))]
    Task<Availability> GetAvailability(string resourceId);
}

public static class SoapNames
{
    public const string Namespace = "http://scm-4164/seats";
}

[DataContract(Namespace = SoapNames.Namespace)]
public class Availability
{
    [DataMember(Order = 1)] public string ResourceId { get; set; } = "";
    [DataMember(Order = 2)] public int Capacity { get; set; }
    [DataMember(Order = 3)] public int Remaining { get; set; }
}

[DataContract(Namespace = SoapNames.Namespace)]
public class AvailabilityFault
{
    [DataMember(Order = 1)] public string Code { get; set; } = "";
    [DataMember(Order = 2)] public string ResourceId { get; set; } = "";
}

/// <summary>Read-only. The numbers come from the Seats service over gRPC.</summary>
public class SeatAvailabilitySoap(EnrolmentManager manager) : ISeatAvailability
{
    public async Task<Availability> GetAvailability(string resourceId)
    {
        try
        {
            var reply = await manager.GetAvailability(resourceId ?? "");
            return new Availability { ResourceId = reply.ResourceId, Capacity = reply.Capacity, Remaining = reply.Remaining };
        }
        catch (ApiException e)
        {
            // SOAP 1.1: "Client" means the request was wrong, "Server" means we failed.
            var faultCode = new FaultCode(e.Status < 500 ? "Client" : "Server");
            var detail = new AvailabilityFault { Code = e.Code, ResourceId = resourceId ?? "" };
            throw new FaultException<AvailabilityFault>(detail, new FaultReason(e.Message), faultCode);
        }
    }
}
