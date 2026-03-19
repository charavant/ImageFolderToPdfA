using ImageFolderToPdfA.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ImageFolderToPdfA.Services;

public sealed class FileScannerService
{
    private static readonly HashSet<string> SupportedExtensions =
    [
        ".jpg",
        ".jpeg",
        ".png",
        ".tif",
        ".tiff"
    ];

    public List<ImageJob> Scan(AppSettings settings)
    {
        var jobs = new List<ImageJob>();

        if (string.IsNullOrWhiteSpace(settings.InputFolder) || !Directory.Exists(settings.InputFolder))
        {
            return jobs;
        }

        Directory.CreateDirectory(settings.OutputFolder);

        foreach (var file in Directory.EnumerateFiles(settings.InputFolder, "*.*", SearchOption.TopDirectoryOnly))
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (!SupportedExtensions.Contains(ext))
            {
                continue;
            }

            var outputName = Path.GetFileNameWithoutExtension(file) + ".pdf";
            var outputPdfPath = Path.Combine(settings.OutputFolder, outputName);

            jobs.Add(new ImageJob
            {
                SourcePath = file,
                OutputPdfPath = outputPdfPath,
                IsTiff = ext is ".tif" or ".tiff"
            });
        }

        return jobs
            .OrderBy(x => x.SourcePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}