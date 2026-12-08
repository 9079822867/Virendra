using System;
using System.ComponentModel.DataAnnotations;

namespace VIRENDRA.Models
{
    public class LoginModel
    {
        [Required(ErrorMessage = "Username is required")]
        [Display(Name = "Username")]
        public string Username { get; set; }

        [Required(ErrorMessage = "Password is required")]
        [DataType(DataType.Password)]
        public string Password { get; set; }

        [Display(Name = "Remember me?")]
        public bool RememberMe { get; set; }

        /// <summary>Page to open after sign-in (?ReturnUrl= from an expired session). Local URLs only.</summary>
        public string ReturnUrl { get; set; }
    }
}
