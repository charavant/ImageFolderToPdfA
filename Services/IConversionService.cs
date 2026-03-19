using ImageFolderToPdfA.Models;
using System.Threading;
using System.Threading.Tasks;

namespace ImageFolderToPdfA.Services;

public interface IConversionService
{
    Task<ConversionResult> ConvertAsync(ImageJob job, AppSettings settings, CancellationToken cancellationToken);
}