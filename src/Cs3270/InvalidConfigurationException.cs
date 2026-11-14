using System;
using System.Collections.Generic;

namespace Cs3270
{
    /// <summary>
    /// Thrown when a <see cref="P3270Client"/> is created with an invalid configuration.
    /// </summary>
    public class InvalidConfigurationException : Exception
    {
        /// <summary>Creates the exception with a default message.</summary>
        public InvalidConfigurationException()
            : this(Array.Empty<string>())
        {
        }

        /// <summary>Creates the exception with the given message.</summary>
        public InvalidConfigurationException(string message)
            : base(message)
        {
            InvalidAttributes = Array.Empty<string>();
        }

        /// <summary>Creates the exception with the given message and inner exception.</summary>
        public InvalidConfigurationException(string message, Exception innerException)
            : base(message, innerException)
        {
            InvalidAttributes = Array.Empty<string>();
        }

        /// <summary>Creates the exception listing the invalid configuration attributes.</summary>
        public InvalidConfigurationException(IReadOnlyList<string> invalidAttributes)
            : base(invalidAttributes.Count == 0
                ? "The configuration is invalid."
                : "The configuration is invalid. Invalid attributes: " + string.Join(", ", invalidAttributes) + ".")
        {
            InvalidAttributes = invalidAttributes;
        }

        /// <summary>The names of the attributes that failed validation (e.g. <c>modelName</c>, <c>hostPort</c>).</summary>
        public IReadOnlyList<string> InvalidAttributes { get; }
    }
}
