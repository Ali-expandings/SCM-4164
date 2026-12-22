using System.Net;
using System.Text;
using System.Xml.Linq;
using Xunit;

namespace ScmTests;

[Trait("Task", "3-SOAP")]
public class SoapTests : TestBase
{
    private static readonly XNamespace Soap11 = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Ns = "http://scm-4164/seats";

    private async Task<(HttpStatusCode Status, XElement Body)> Call(string course)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, SoapUrl)
        {
            Content = new StringContent($"""
                <s:Envelope xmlns:s="{Soap11}">
                  <s:Body><GetAvailability xmlns="{Ns}"><resourceId>{course}</resourceId></GetAvailability></s:Body>
                </s:Envelope>
                """, Encoding.UTF8, "text/xml")
        };
        request.Headers.Add("SOAPAction", "\"http://scm-4164/seats/SeatAvailability/GetAvailability\"");
        var response = await Http.SendAsync(request);
        var xml = XDocument.Parse(await response.Content.ReadAsStringAsync());
        return (response.StatusCode, xml.Root!.Element(Soap11 + "Body")!);
    }

    [Fact]
    public async Task Response_shows_the_seats_taken_by_a_REST_enrolment()
    {
        await Created("TEAM-A", R1, 3);

        var (status, body) = await Call(R1);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("4184", body.Descendants(Ns + "Capacity").Single().Value);
        Assert.Equal("4181", body.Descendants(Ns + "Remaining").Single().Value);
    }

    [Fact]
    public async Task Invalid_resource_id_is_a_SOAP_fault()
    {
        var (status, body) = await Call("4164-R9");

        Assert.Equal(HttpStatusCode.InternalServerError, status); // SOAP 1.1 sends every fault with HTTP 500
        var fault = body.Element(Soap11 + "Fault")!;
        Assert.EndsWith(":Client", fault.Element("faultcode")!.Value);
        Assert.Equal("Resource '4164-R9' does not exist.", fault.Element("faultstring")!.Value);
        Assert.Equal("RESOURCE_NOT_FOUND", fault.Descendants(Ns + "Code").Single().Value);
    }

    [Fact]
    public async Task Seats_service_down_is_a_server_fault()
    {
        await StopSeatsService();
        var (_, body) = await Call(R1);
        Assert.EndsWith(":Server", body.Element(Soap11 + "Fault")!.Element("faultcode")!.Value);
        await StartSeatsService();
    }

    [Fact]
    public async Task Wsdl_describes_the_operation_with_a_SOAP_1_1_binding()
    {
        var wsdl = await Http.GetStringAsync($"{SoapUrl}?singleWsdl");
        Assert.Contains("GetAvailability", wsdl);
        Assert.Contains("http://schemas.xmlsoap.org/wsdl/soap/", wsdl);
        Assert.Contains($"location=\"{SoapUrl}\"", wsdl); // clients are sent to the SOAP port, not the REST port
    }

    [Fact]
    public async Task Soap_is_not_reachable_on_the_REST_port()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Http.GetAsync($"{RestUrl}/soap/availability?wsdl")).StatusCode);
    }
}
