using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Enums
{
    public enum GridColumnType
    {
        Text,
        Number,
        DateTime,
        Image,
        Status,
        Boolean
    }

    public enum GridColumnMode
    {
        Default,
        Custom
    }
}
