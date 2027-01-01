using BrewIoT.Shared.Models.V1;
using Microsoft.AspNetCore.Mvc;

namespace BrewIoT.Server.Web.Pages.Devices;

public class IndexModel(OperatorClient api) : ApiPage
{
    public DeviceDto[] Items { get; private set; } = [];
    public int Offset { get; private set; }

    public Task<IActionResult> OnGetAsync(int offset, CancellationToken ct)
    {
        Offset = Math.Max(0, offset);
        return CallAsync(async () => Items = await api.DevicesAsync(Offset, ct: ct), redirect: false);
    }

    public Task<IActionResult> OnPostRegisterAsync(DeviceCreate input, CancellationToken ct) =>
        CallAsync(() => api.RegisterAsync(input, ct));

    public Task<IActionResult> OnPostRenameAsync(Guid id, DeviceEdit input, CancellationToken ct) =>
        CallAsync(() => api.RenameAsync(id, input, ct));

    public Task<IActionResult> OnPostArchiveAsync(Guid id, long version, CancellationToken ct) =>
        CallAsync(() => api.ArchiveDeviceAsync(id, version, ct));
}
