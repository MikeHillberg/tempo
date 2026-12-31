using System;

namespace Tempo
{
    public class NupkgException : Exception
    {
        public NupkgException(Exception innerException)
            : base("Nupkg package exception", innerException)
        {
        }

    }
}
