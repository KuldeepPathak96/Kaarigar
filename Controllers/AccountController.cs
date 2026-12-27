using Kaarigar.Services;
using Kaarigar.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Linq;

namespace Kaarigar.Controllers
{
    [EnableRateLimiting("AuthEndpoints")]
    public class AccountController : Controller
    {
        private readonly IAuthService _authService;
        private readonly IPasswordResetService _passwordResetService;
        private readonly IEmployerProfileService _employerProfileService;
        private readonly IEmployeeProfileService _employeeProfileService;
        private readonly IGeocodingService _geocodingService;
        private readonly IBusinessCategoryService _businessCategoryService;
        private readonly ILogger<AccountController> _logger;

        public AccountController(
            IAuthService authService,
            IPasswordResetService passwordResetService,
            IEmployerProfileService employerProfileService,
            IEmployeeProfileService employeeProfileService,
            IGeocodingService geocodingService,
            IBusinessCategoryService businessCategoryService,
            ILogger<AccountController> logger)
        {
            _authService = authService;
            _passwordResetService = passwordResetService;
            _employerProfileService = employerProfileService;
            _employeeProfileService = employeeProfileService;
            _geocodingService = geocodingService;
            _businessCategoryService = businessCategoryService;
            _logger = logger;
        }

        /// <summary>Business Category options for the Employer Register dropdown — same source as the Employer Profile page.</summary>
        private async Task<List<Microsoft.AspNetCore.Mvc.Rendering.SelectListItem>> GetBusinessCategoryOptionsAsync()
        {
            var categories = await _businessCategoryService.GetAllAsync();
            return categories
                .Where(c => c.IsActiveFl)
                .OrderBy(c => c.CategoryName)
                .Select(c => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(c.CategoryName, c.BusinessCategoryId.ToString()))
                .ToList();
        }

        // ── LOGOUT ────────────────────────────────────────────────────────────

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await UserSession.SignOutAsync(HttpContext);
            return RedirectToAction(nameof(Login));
        }

        // ── LOGIN ─────────────────────────────────────────────────────────────

        [HttpGet]
        public IActionResult Login()
        {
            return View(new LoginModel());
        }

        /// <summary>
        /// AJAX endpoint: user clicks "Send OTP" on the Login page. Returns JSON
        /// so the page can reveal the OTP field without a full reload.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SendLoginOtp([FromForm] string contactNbr)
        {
            if (string.IsNullOrWhiteSpace(contactNbr) || contactNbr.Trim().Length != 10)
                return Json(new { success = false, message = "Enter a valid 10-digit mobile number." });

            var result = await _authService.RequestLoginOtpAsync(contactNbr.Trim());
            return Json(new
            {
                success = result.Success,
                message = result.Message,
                expiresInSeconds = result.Success ? Kaarigar.Services.AuthService.LoginOtpValiditySeconds : 0
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginModel vm)
        {
            if (vm.LoginMethodCd == "PASSWORD")
            {
                ModelState.Remove(nameof(vm.OtpCd));
                if (string.IsNullOrWhiteSpace(vm.Password))
                    ModelState.AddModelError(nameof(vm.Password), "Password is required.");
            }
            else
            {
                ModelState.Remove(nameof(vm.Password));
                if (string.IsNullOrWhiteSpace(vm.OtpCd))
                    ModelState.AddModelError(nameof(vm.OtpCd), "Enter the 4-digit OTP.");
            }

            if (!ModelState.IsValid)
                return View(vm);

            ServiceResult result;
            UserAccount? user;

            if (vm.LoginMethodCd == "PASSWORD")
            {
                var loginModel = new LoginModel
                {
                    ContactNbr = vm.ContactNbr,
                    Password = vm.Password
                };
                (result, user) = await _authService.LoginAsync(loginModel);
            }
            else
            {
                (result, user) = await _authService.LoginWithOtpAsync(vm.ContactNbr, vm.OtpCd ?? string.Empty);
            }

            if (result.Success && user != null)
            {
                await UserSession.SignInAsync(HttpContext, user);
                return RedirectToAction("Index", "Dashboard");
            }

            ViewBag.ErrorMessage = result.Message;
            return View(vm);
        }

        // ── ADMIN LOGIN (Screen A-01) ────────────────────────────────────────
        // Deliberately separate from the public /account/login flow above:
        // not linked from any public page/nav, uses AdminLoginAsync (which
        // rejects non-ADMIN accounts even with a correct password), and on
        // success always lands on /dashboard/admin rather than the generic
        // role router.

        [HttpGet("/admin/login")]
        public IActionResult AdminLogin()
        {
            return View(new LoginModel());
        }

        [HttpPost("/admin/login")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AdminLogin(LoginModel vm)
        {
            if (!ModelState.IsValid)
                return View(vm);

            var (result, user) = await _authService.AdminLoginAsync(vm);

            if (result.Success && user != null)
            {
                await UserSession.SignInAsync(HttpContext, user);
                return RedirectToAction("Admin", "Dashboard");
            }

            ViewBag.ErrorMessage = result.Message;
            return View(vm);
        }

        // ── REGISTER ──────────────────────────────────────────────────────────

        public async Task<IActionResult> Register([FromQuery] string? role)
        {
            // Default registration role is WORKER
            var currentRole = string.IsNullOrWhiteSpace(role)
                ? "EMPLOYEE"
                : role.Trim().ToUpperInvariant() == "EMPLOYER"
                    ? "EMPLOYER"
                    : "EMPLOYEE";

            ViewBag.CurrentRole = currentRole;

            var vm = new RegisterModel
            {
                RoleCd = currentRole
            };

            vm.BusinessCategoryOptions =
                await GetBusinessCategoryOptionsAsync();

            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(RegisterModel vm)
        {
            vm.RoleCd = vm.RoleCd?.Trim().ToUpperInvariant();

            if (vm.RoleCd != "EMPLOYER" && vm.RoleCd != "EMPLOYEE")
            {
                vm.RoleCd = "EMPLOYEE";
            }
            if (vm.RoleCd == "EMPLOYER")
            {
                ModelState.Remove(nameof(vm.WorkCategoryId));
                ModelState.Remove(nameof(vm.SelectedSkillIds));
                ModelState.Remove(nameof(vm.DocumentSubtypeCd));
                ModelState.Remove(nameof(vm.IdLastFourDigitTxt));

                // [Required] doesn't reliably fire for nullable value types
                // bound from an empty <select>, so validate explicitly.
                if (vm.BusinessCategoryId is null or <= 0)
                {
                    ModelState.AddModelError(nameof(vm.BusinessCategoryId), "Please select your business category.");
                }
            }
            else
            {
                ModelState.Remove(nameof(vm.CompanyName));
                ModelState.Remove(nameof(vm.BusinessCategoryId));

                if (vm.WorkCategoryId is null or <= 0)
                {
                    ModelState.AddModelError(nameof(vm.WorkCategoryId), "Please select your work preference.");
                }

                // Same reasoning as above — [Required]/[MinLength] on a List<int>
                // bound from dynamically-added checkboxes isn't reliable enough
                // to trust alone; check the actual count server-side.
                if (vm.SelectedSkillIds is null || vm.SelectedSkillIds.Count == 0)
                {
                    ModelState.AddModelError(nameof(vm.SelectedSkillIds), "Please select at least one skill.");
                }
            }

            if (!ModelState.IsValid)
            {
                ViewBag.CurrentRole = vm.RoleCd ?? "EMPLOYER";
                vm.BusinessCategoryOptions = await GetBusinessCategoryOptionsAsync();
                return View(vm);
            }

            var registerModel = new RegisterModel
            {
                FirstName = vm.FirstName,
                LastName = vm.LastName,
                ContactNbr = vm.ContactNbr,
                EmailId = vm.EmailId,
                RoleCd = vm.RoleCd,
                Password = vm.Password,
                ConfirmPassword = vm.ConfirmPassword,
                CompanyName = vm.CompanyName,
                BusinessCategoryId = vm.BusinessCategoryId,
                CityName = vm.CityName,
                AreaAddressTxt = vm.AreaAddressTxt,
                WorkCategoryId = vm.WorkCategoryId,
                SelectedSkillIds = vm.SelectedSkillIds,
                DocumentSubtypeCd = vm.DocumentSubtypeCd,
                IdLastFourDigitTxt = vm.IdLastFourDigitTxt,
                AgreeToTerms = vm.AgreeToTerms
            };

            var result = await _authService.RegisterAsync(registerModel);

            if (result.Success)
            {
                ViewBag.Registered = true;
                ViewBag.CurrentRole = vm.RoleCd;
                ViewBag.SubmittedPhone = vm.ContactNbr;
                return View(vm);
            }

            ViewBag.ErrorMessage = result.Message;
            ViewBag.CurrentRole = vm.RoleCd ?? "EMPLOYER";
            vm.BusinessCategoryOptions = await GetBusinessCategoryOptionsAsync();
            return View(vm);
        }

        // ── FORGOT PASSWORD — Step 1: enter registered email ────────────────────

        [HttpGet]
        public IActionResult ForgotPassword()
        {
            return View(new ForgotPasswordModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordModel vm)
        {
            if (!ModelState.IsValid)
                return View(vm);

            var result = await _passwordResetService.RequestOtpAsync(vm);

            if (!result.Success)
            {
                ViewBag.ErrorMessage = result.Message;
                return View(vm);
            }

            TempData["InfoMessage"] = result.Message;
            TempData["ResetEmail"] = vm.EmailId.Trim().ToLowerInvariant();

            return RedirectToAction(nameof(VerifyOtp));
        }

        // ── FORGOT PASSWORD — Step 2: enter OTP received by email ───────────────

        [HttpGet]
        public IActionResult VerifyOtp()
        {
            var email = TempData.Peek("ResetEmail") as string;
            if (string.IsNullOrEmpty(email))
                return RedirectToAction(nameof(ForgotPassword));

            if (TempData["InfoMessage"] is string info)
                ViewBag.InfoMessage = info;

            return View(new VerifyOtpModel { EmailId = email });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> VerifyOtp(VerifyOtpModel vm)
        {
            if (!ModelState.IsValid)
                return View(vm);

            var result = await _passwordResetService.VerifyOtpAsync(vm);

            if (!result.Success)
            {
                ViewBag.ErrorMessage = result.Message;
                return View(vm);
            }

            TempData["ResetEmail"] = vm.EmailId.Trim().ToLowerInvariant();
            TempData["ResetOtp"] = vm.OtpCd.Trim();

            return RedirectToAction(nameof(ResetPassword));
        }

        // ── FORGOT PASSWORD — Step 3: set new password ───────────────────────────

        [HttpGet]
        public IActionResult ResetPassword()
        {
            var email = TempData.Peek("ResetEmail") as string;
            var otp = TempData.Peek("ResetOtp") as string;

            if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(otp))
                return RedirectToAction(nameof(ForgotPassword));

            return View(new ResetPasswordModel { EmailId = email, OtpCd = otp });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(ResetPasswordModel vm)
        {
            if (!ModelState.IsValid)
                return View(vm);

            var result = await _passwordResetService.ResetPasswordAsync(vm);

            if (!result.Success)
            {
                ViewBag.ErrorMessage = result.Message;
                return View(vm);
            }

            TempData["SuccessMessage"] = result.Message;
            return RedirectToAction(nameof(Login));
        }

        // ── EMPLOYER PROFILE (Screen E-02) ───────────────────────────────────────

        [HttpGet("/account/profile")]
        [Authorize(Roles = "EMPLOYER,EMPLOYEE")]
        public async Task<IActionResult> Profile()
        {
            var session = UserSession.FromContext(HttpContext);

            if (session.IsEmployee)
            {
                var employeeVm = await _employeeProfileService.GetProfileAsync(session.UserAccountId);
                if (employeeVm == null)
                    return RedirectToAction(nameof(Login));

                return View("EmployeeProfile", employeeVm);
            }

            var vm = await _employerProfileService.GetProfileAsync(session.UserAccountId);

            if (vm == null)
                return RedirectToAction(nameof(Login));

            return View(vm);
        }

        [HttpPost("/account/profile")]
        [Authorize(Roles = "EMPLOYER")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Profile(EmployerProfileViewModel vm)
        {
            var session = UserSession.FromContext(HttpContext);

            if (!ModelState.IsValid)
            {
                await RepopulateDropdownAsync(vm);
                return View(vm);
            }

            var result = await _employerProfileService.UpdateProfileAsync(
                session.UserAccountId, vm, HttpContext.Connection.RemoteIpAddress?.ToString());

            if (!result.Success)
            {
                ViewBag.ErrorMessage = result.Message;
                await RepopulateDropdownAsync(vm);
                return View(vm);
            }

            TempData["SuccessMessage"] = result.Message;
            return RedirectToAction(nameof(Profile));
        }

        // ── EMPLOYEE PROFILE (Screen W-02) ────────────────────────────────────
        // Separate POST route from the Employer one above (both GETs share
        // /account/profile and branch by role instead — see Profile() above).

        [HttpPost("/account/employee-profile")]
        [Authorize(Roles = "EMPLOYEE")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EmployeeProfile(EmployeeProfileViewModel vm)
        {
            var requestId = HttpContext.TraceIdentifier;

            try
            {
                _logger.LogInformation(
                    "Employee profile update started. RequestId: {RequestId}",
                    requestId);

                var session = UserSession.FromContext(HttpContext);

                if (!ModelState.IsValid)
                {
                    _logger.LogWarning(
                        "Employee profile validation failed. RequestId: {RequestId}",
                        requestId);

                    await RepopulateEmployeeOptionsAsync(vm);
                    return View("EmployeeProfile", vm);
                }

                _logger.LogInformation(
                    "Calling EmployeeProfileService. RequestId: {RequestId}",
                    requestId);

                var result = await _employeeProfileService.UpdateProfileAsync(
                    session.UserAccountId,
                    vm,
                    HttpContext.Connection.RemoteIpAddress?.ToString());

                if (!result.Success)
                {
                    _logger.LogWarning(
                        "Employee profile update returned failure. Message: {Message}. RequestId: {RequestId}",
                        result.Message,
                        requestId);

                    ViewBag.ErrorMessage = result.Message;

                    await RepopulateEmployeeOptionsAsync(vm);
                    return View("EmployeeProfile", vm);
                }

                _logger.LogInformation(
                    "Employee profile update successful. RequestId: {RequestId}",
                    requestId);

                TempData["SuccessMessage"] = result.Message;

                return RedirectToAction(nameof(Profile));
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Unhandled exception in EmployeeProfile POST. RequestId: {RequestId}",
                    requestId);

                throw;
            }
        }

        private async Task RepopulateEmployeeOptionsAsync(EmployeeProfileViewModel vm)
        {
            // On a validation failure we still need the skill list and
            // existing file info re-populated, since the posted form doesn't
            // carry them.
            var session = UserSession.FromContext(HttpContext);
            var fresh = await _employeeProfileService.GetProfileAsync(session.UserAccountId);
            if (fresh == null) return;

            vm.SkillOptions = fresh.SkillOptions;
            vm.ExistingIdProofFileName = fresh.ExistingIdProofFileName;
            vm.IdProofReviewStatusCd = fresh.IdProofReviewStatusCd;
            vm.ExistingCvFileName = fresh.ExistingCvFileName;
            vm.CvReviewStatusCd = fresh.CvReviewStatusCd;
            vm.ProfileCompletenessPercent = fresh.ProfileCompletenessPercent;
        }

        // ── Helpers ───────────────────────────────────────────────────────────────

        private async Task RepopulateDropdownAsync(EmployerProfileViewModel vm)
        {
            // On a validation failure we still need the dropdown options and
            // existing file info re-populated, since the posted form doesn't
            // carry them.
            var session = UserSession.FromContext(HttpContext);
            var fresh = await _employerProfileService.GetProfileAsync(session.UserAccountId);
            if (fresh == null) return;

            vm.BusinessCategoryOptions = fresh.BusinessCategoryOptions;
            vm.ExistingLogoPath = fresh.ExistingLogoPath;
            vm.ExistingProofFileName = fresh.ExistingProofFileName;
            vm.ProofReviewStatusCd = fresh.ProofReviewStatusCd;
        }

        [HttpGet("/account/profile/reverse-geocode")]
        [Authorize(Roles = "EMPLOYER,EMPLOYEE")]
        public async Task<IActionResult> ReverseGeocode(decimal lat, decimal lng)
        {
            if (lat < -90 || lat > 90 || lng < -180 || lng > 180)
                return BadRequest(new { message = "Invalid coordinates." });

            var result = await _geocodingService.ReverseGeocodeAsync(lat, lng);

            // Even if Google can't resolve a city name, the lat/lng itself was
            // already captured client-side and will still be saved with the
            // profile — city lookup failing is not a hard failure here.
            return Json(new { cityName = result?.CityName });
        }

    }
}
