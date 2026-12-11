using System.Collections.Generic;
using VIRENDRA.Infrastructure;

namespace VIRENDRA.Models
{
    public class RolePermissionLine
    {
        public PermissionModule Module { get; set; }
        public bool CanView   { get; set; }
        public bool CanEdit   { get; set; }
        /// <summary>The code gives this role the screen by default.</summary>
        public bool IsDefault { get; set; }
        /// <summary>Not given by default, but may be given (staff extra access).</summary>
        public bool IsExtra   { get; set; }
        /// <summary>false = shown for completeness only: always on, or never given to this role (admin-only / user-only screen).</summary>
        public bool Grantable { get; set; } = true;
    }

    public class RolePermissionViewModel
    {
        public byte RoleId   { get; set; }
        public bool AnySaved { get; set; }
        public List<RolePermissionLine> Rows { get; set; } = new List<RolePermissionLine>();
    }
}
