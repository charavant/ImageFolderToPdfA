using System;
using System.Collections.Generic;
using System.IO;

namespace ImageFolderToPdfA.Models
{
    public enum ConversionEngine
    {
        ITextPdfOcr = 1,
        IronOcr = 2
    }

    public sealed class AppSettings
    {
        public string InputFolder { get; set; }
        public string OutputFolder { get; set; }
        public string TessdataFolder { get; set; }
        public string IccProfilePath { get; set; }
        public string Languages { get; set; }
        public bool OverwriteExisting { get; set; }
        public bool SkipIfOutputExists { get; set; }
        public bool EnableOcr { get; set; }
        public ConversionEngine Engine { get; set; }

        // Νέο: προαιρετικό font path για invisible OCR layer.
        // Αν μείνει κενό, το service θα ψάξει μόνο του σε system fonts.
        public string OcrOverlayFontPath { get; set; }

        public AppSettings()
        {
            InputFolder = string.Empty;
            OutputFolder = string.Empty;
            TessdataFolder = string.Empty;
            IccProfilePath = string.Empty;
            Languages = "ell+eng";
            OverwriteExisting = false;
            SkipIfOutputExists = true;
            EnableOcr = true;
            Engine = ConversionEngine.ITextPdfOcr;
            OcrOverlayFontPath = string.Empty;
        }
    }

    public sealed class ImageJob
    {
        // Παλιό single-file mode
        public string SourcePath { get; set; }

        // Νέο batch mode: αν έχει τιμές, αυτές υπερισχύουν του SourcePath
        public List<string> SourcePaths { get; set; }

        public string OutputPdfPath { get; set; }
        public bool IsTiff { get; set; }

        public string FileName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(SourcePath))
                {
                    return Path.GetFileName(SourcePath);
                }

                if (SourcePaths != null && SourcePaths.Count > 0)
                {
                    return "BatchJob";
                }

                return string.Empty;
            }
        }

        public ImageJob()
        {
            SourcePath = string.Empty;
            SourcePaths = new List<string>();
            OutputPdfPath = string.Empty;
            IsTiff = false;
        }
    }

    public sealed class BatchPdfARequest
    {
        public List<string> SourcePaths { get; set; }
        public string OutputPdfPath { get; set; }

        public BatchPdfARequest()
        {
            SourcePaths = new List<string>();
            OutputPdfPath = string.Empty;
        }
    }

    public sealed class ConversionResult
    {
        public string SourcePath { get; set; }
        public string OutputPdfPath { get; set; }
        public bool Success { get; set; }
        public string Message { get; set; }
        public TimeSpan Duration { get; set; }

        public ConversionResult()
        {
            SourcePath = string.Empty;
            OutputPdfPath = string.Empty;
            Success = false;
            Message = string.Empty;
            Duration = TimeSpan.Zero;
        }
    }
}