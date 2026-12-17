using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using BootToOS.Security;

namespace BootToOS.Localization
{
    /// <summary>
    /// Bilingual EN/AR localization manager with automatic OS-culture detection and RTL/LTR direction.
    /// </summary>
    internal static class LocalizationManager
    {
        public static string CurrentLanguage { get; private set; } = "en";
        public static bool IsArabic => string.Equals(CurrentLanguage, "ar", StringComparison.OrdinalIgnoreCase);
        public static FlowDirection FlowDirection => IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        /// <summary>
        /// Used only by the screenshot tool (tools/Screenshots) to render both languages
        /// regardless of the language saved on the machine. Never set by the app itself.
        /// </summary>
        internal static string? ForcedLanguage { get; set; }

        public static void Initialize(string? configuredLanguage = null)
        {
            string lang = (ForcedLanguage ?? configuredLanguage ?? ProtectedConfigStore.LoadSettings().Language).ToLowerInvariant();
            if (lang == "auto")
            {
                string osLang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                CurrentLanguage = string.Equals(osLang, "ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en";
            }
            else
            {
                CurrentLanguage = lang == "ar" ? "ar" : "en";
            }
        }

        public static string T(string key)
        {
            Dictionary<string, string> table = IsArabic ? Arabic : English;
            if (table.TryGetValue(key, out string? value))
                return value;
            return English.TryGetValue(key, out string? fallback) ? fallback : key;
        }

        public static string Format(string key, params object[] args)
        {
            return string.Format(CultureInfo.CurrentCulture, T(key), args);
        }

        private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
        {
            ["AppTitle"] = "BootToOS",
            ["AppSubtitle"] = "Instant UEFI Dual-Boot Switcher",
            ["WindowTitleMain"] = "BootToOS — Instant UEFI Dual-Boot Switcher",
            ["SelectTargetTitle"] = "Select Operating System to Boot",
            ["SelectTargetHint"] = "Choose a UEFI OS below and click Boot to switch for the next restart.",
            ["Refresh"] = "Refresh",
            ["Settings"] = "Settings",
            ["CompatibilityButton"] = "Compatibility",
            ["BootSelected"] = "Boot Selected OS",
            ["Cancel"] = "Cancel",
            ["Close"] = "Close",
            ["DialogYes"] = "Yes",
            ["DialogNo"] = "No",
            ["DialogOk"] = "OK",
            ["Scanning"] = "Scanning UEFI entries and EFI partitions...",
            ["NoTargetsFound"] = "No bootable UEFI entries or EFI loaders were found.",
            ["BadgeRegistered"] = "Registered in UEFI",
            ["BadgeDiscovered"] = "On EFI Disk (Not in UEFI menu)",
            ["BadgeCurrentOs"] = "Current Windows",
            ["BadgeFallback"] = "Disk default loader",
            ["ShowAllTargets"] = "Show extra boot entries ({0})",
            ["HideExtraTargets"] = "Hide extra boot entries",
            ["ShowAllTargetsTip"] = "Hidden by default: disk default loaders (\\EFI\\BOOT, usually a copy of another entry) and loaders that are not in the UEFI boot menu (often left over from an old install).",
            ["BadgePinned"] = "Pinned",
            ["StatusUefiOk"] = "UEFI Mode",
            ["StatusBiosUnsupported"] = "Legacy BIOS (Unsupported)",
            ["StatusSecureBootOn"] = "Secure Boot: ON",
            ["StatusSecureBootOff"] = "Secure Boot: OFF",
            ["StatusServiceOn"] = "Lock-Screen Service: Active",
            ["StatusServiceOff"] = "Lock-Screen Service: Disabled",
            ["ConfirmCreateEntryTitle"] = "Create UEFI Boot Entry",
            ["ConfirmCreateEntryBody"] = "'{0}' exists on EFI partition ({1}) but is not yet registered in UEFI NVRAM.\n\nCreate a UEFI entry for '{2}' and reboot into it once?\n\n{3}",
            ["ConfirmBitLockerWarning"] = "Warning: BitLocker is active on Windows. Make sure you have your BitLocker recovery key backed up before modifying UEFI entries.",
            ["ConfirmBootTitle"] = "Confirm Reboot",
            ["ConfirmBootBody"] = "Set next one-time boot to '{0}' and reboot now?",
            ["BootFailedTitle"] = "Boot Error",
            ["BootFailedBody"] = "Failed to switch boot target:\n{0}",
            ["SettingsWindowTitle"] = "BootToOS — Settings & Diagnostics",
            ["TabSettings"] = "Settings",
            ["TabDiagnostics"] = "Compatibility & Recovery",
            ["LanguageLabel"] = "Interface Language",
            ["LangAuto"] = "Automatic (System Language)",
            ["LangEnglish"] = "English",
            ["LangArabic"] = "Arabic (العربية)",
            ["LockScreenSection"] = "Lock-Screen Quick Switch (Winlogon)",
            ["EnableLockScreenLabel"] = "Enable Lock-Screen Boot Service (disabled by default)",
            ["EnableLockScreenWarning"] = "Security notice: this allows rebooting to another OS from the Windows Lock Screen. A BootToOS PIN is required, and only OS entries already registered in UEFI can be chosen there.",
            ["PinRequiredLabel"] = "BootToOS PIN (required for the Lock Screen)",
            ["PinReuseWarning"] = "Use a new PIN of at least 6 characters. Do not reuse your Windows password, Windows PIN or bank card PIN.",
            ["PinPlaceholder"] = "Enter PIN (6–64 chars)",
            ["PinConfigured"] = "PIN status: Configured",
            ["PinNotConfigured"] = "PIN status: Not set",
            ["SetPinButton"] = "Set / Update PIN",
            ["ClearPinButton"] = "Remove PIN",
            ["PinTooShort"] = "PIN must be between 6 and 64 characters.",
            ["PinUpdated"] = "Lock-screen PIN updated securely.",
            ["PinCleared"] = "Lock-screen PIN removed.",
            ["PinClearedLockOff"] = "Lock-screen PIN removed. The Lock-Screen feature needs a PIN, so it was unticked. Click Save to apply.",
            ["LockScreenNeedsPin"] = "Set a BootToOS PIN before enabling the Lock-Screen feature.",
            ["ShowAppsLabel"] = "Show open apps warning on Lock Screen after the PIN is entered (off by default for privacy)",
            ["ForceCloseLabel"] = "Allow forced close (/f) of open apps on Lock Screen",
            ["HotkeyLabel"] = "Lock-Screen Shortcut",
            ["HotkeyHint"] = "Click the box and press your desired key combination (requires Ctrl, Alt, or Shift + a key).",
            ["TimeoutLabel"] = "Lock-Screen Dialog Timeout (seconds)",
            ["PinnedOsLabel"] = "Pinned Default OS (for --boot-pinned)",
            ["NoPinnedOs"] = "None (always ask)",
            ["SaveSettings"] = "Save & Apply",
            ["SettingsSaved"] = "Settings saved and applied.",
            ["SettingsSaveError"] = "Failed to save settings:\n{0}",
            ["ErrorUnknownLoaderPartition"] = "BootToOS could not tell which EFI partition this loader is on, so it did not create a boot entry for it (it could point at the wrong disk).",
            ["ServiceSetupFailed"] = "Your settings were saved, but the Lock-Screen service could not be set up, so the Lock-Screen switch is off:\n{0}",
            ["ErrorUnsafeSourceFolder"] = "To enable the Lock-Screen switch, install BootToOS with its installer first. Running it from a folder like Downloads is not safe for a service that runs as SYSTEM: {0}",
            ["DiagRunButton"] = "Re-check Compatibility",
            ["DiagCleanCreated"] = "Remove BootToOS Created Entries",
            ["DiagCleanConfirm"] = "Remove {0} UEFI entry/entries created by BootToOS? (Windows Boot Manager will not be touched.)",
            ["DiagCleanDone"] = "Cleanup complete. Removed: {0}.",
            ["DiagNoCreated"] = "No UEFI entries created by BootToOS are currently tracked.",
            ["FeedbackSection"] = "Feedback & Problem Reports",
            ["FeedbackHint"] = "Found a bug or have an idea? Reports open in your browser with your system details filled in (no user names or file contents). Security problems are reported privately.",
            ["ReportBugButton"] = "Report a problem",
            ["ReportSecurityButton"] = "Report a security issue",
            ["ReportOpenFailed"] = "Could not open the browser. Please visit:\n{0}",
            ["DiagFirmware"] = "Firmware Mode",
            ["DiagArch"] = "Architecture",
            ["DiagSecureBoot"] = "Secure Boot",
            ["DiagBitLocker"] = "BitLocker (OS Drive)",
            ["DiagFastStartup"] = "Windows Fast Startup",
            ["DiagService"] = "Lock-Screen Service",
            ["DiagLastAttempt"] = "Last Boot Target",
            ["DiagEspCount"] = "Fixed EFI Partitions Found",
            ["StateEnabled"] = "Enabled",
            ["StateDisabled"] = "Disabled",
            ["StateUnknown"] = "Unknown",
            ["StateServiceRunning"] = "Installed & Running",
            ["StateServiceStopped"] = "Installed (Stopped)",
            ["StateServiceNotInstalled"] = "Not Installed",
            ["LockTitle"] = "BootToOS — Lock Screen Switch",
            ["LockSubtitle"] = "Choose a target OS to reboot into once.",
            ["LockPinPrompt"] = "Enter BootToOS PIN to unlock OS switch:",
            ["LockUnlockButton"] = "Unlock",
            ["LockPinInvalid"] = "Incorrect PIN.",
            ["LockLockoutMsg"] = "Too many failed attempts. Locked for {0}s.",
            ["LockPrivacyNotice"] = "Session check: Another session may be active. Rebooting from the lock screen may close unsaved work.",
            ["LockAppsWarningTitle"] = "Warning: {0} open app(s) detected in an active session!",
            ["LockAppsPreview"] = "Preview open apps ({0})",
            ["LockHideApps"] = "Hide apps list ({0})",
            ["LockConfirmBoot"] = "Reboot to Selected OS",
            ["LockCancelCountdown"] = "Cancel ({0}s)",
            ["LockNoOs"] = "No other OS registered in UEFI. Register it once from the BootToOS app while signed in to Windows.",
            ["LockPinMissing"] = "No BootToOS PIN is set, so the Lock-Screen switch stays locked. Sign in to Windows and set a PIN in BootToOS Settings.",
            ["LockPinUnreadable"] = "The BootToOS PIN could not be read, so the Lock-Screen switch stays locked. Sign in to Windows and set the PIN again in BootToOS Settings.",
            ["ServiceDisplayName"] = "BootToOS Lock-Screen Service",
            ["ServiceDescription"] = "Allows authorized UEFI OS switching via hotkey on the Windows lock screen when explicitly enabled.",
            ["ErrorLegacyBios"] = "Legacy BIOS mode detected. BootToOS requires UEFI mode.",
            ["ErrorInvalidGuid"] = "Invalid UEFI entry identifier.",
            ["ErrorUefiBootSet"] = "Failed to set UEFI bootsequence.",
            ["ErrorNotElevated"] = "Administrator privileges are required.",
            ["ErrorRebootFailed"] = "The next boot target was set, but Windows could not be restarted automatically. Restart manually to boot into it.",
            ["ErrorRebootFailedCode"] = "The next boot target was set, but Windows refused to restart (error {0}). Restart manually to boot into it.",
            ["ErrorUnsafeInstallPath"] = "Refused to register service from a user-writable or symlinked path: {0}"
        };

        private static readonly Dictionary<string, string> Arabic = new(StringComparer.Ordinal)
        {
            ["AppTitle"] = "BootToOS",
            ["AppSubtitle"] = "مبدّل أنظمة الإقلاع السريع (UEFI)",
            ["WindowTitleMain"] = "BootToOS — مبدّل أنظمة الإقلاع السريع (UEFI)",
            ["SelectTargetTitle"] = "اختر نظام التشغيل للإقلاع إليه",
            ["SelectTargetHint"] = "اختر نظام UEFI من القائمة أدناه ثم اضغط إقلاع للتبديل لمرة واحدة.",
            ["Refresh"] = "تحديث",
            ["Settings"] = "الإعدادات",
            ["CompatibilityButton"] = "فحص التوافق",
            ["BootSelected"] = "إقلاع للنظام المحدد",
            ["Cancel"] = "إلغاء",
            ["Close"] = "إغلاق",
            ["DialogYes"] = "نعم",
            ["DialogNo"] = "لا",
            ["DialogOk"] = "حسناً",
            ["Scanning"] = "جارٍ فحص مدخلات UEFI وأقسام EFI...",
            ["NoTargetsFound"] = "لم يتم العثور على مدخلات UEFI أو محمّلات EFI صالحة للإقلاع.",
            ["BadgeRegistered"] = "مسجّل في UEFI",
            ["BadgeDiscovered"] = "على قرص EFI (غير مسجّل في UEFI)",
            ["BadgeCurrentOs"] = "ويندوز الحالي",
            ["BadgeFallback"] = "المحمّل الافتراضي للقرص",
            ["ShowAllTargets"] = "إظهار خيارات الإقلاع الإضافية ({0})",
            ["HideExtraTargets"] = "إخفاء خيارات الإقلاع الإضافية",
            ["ShowAllTargetsTip"] = "يُخفى تلقائياً: المحمّل الافتراضي لكل قرص (\\EFI\\BOOT، وغالباً نسخة من خيار آخر)، والمحمّلات غير المسجّلة في قائمة إقلاع UEFI (وغالباً بقايا تثبيت قديم).",
            ["BadgePinned"] = "مثبّت كافتراضي",
            ["StatusUefiOk"] = "وضع UEFI",
            ["StatusBiosUnsupported"] = "Legacy BIOS (غير مدعوم)",
            ["StatusSecureBootOn"] = "Secure Boot: مفعّل",
            ["StatusSecureBootOff"] = "Secure Boot: معطّل",
            ["StatusServiceOn"] = "خدمة شاشة القفل: مفعّلة",
            ["StatusServiceOff"] = "خدمة شاشة القفل: معطّلة",
            ["ConfirmCreateEntryTitle"] = "إنشاء مدخل إقلاع UEFI",
            ["ConfirmCreateEntryBody"] = "النظام: \u2068{2}\u2069\nالمسار: \u2068{0}\u2069 ({1})\n\nهذا المحمّل موجود على قرص EFI لكنه غير مسجّل بعد في ذاكرة UEFI.\nهل تريد إنشاء مدخل إقلاع له وإعادة التشغيل إليه لمرة واحدة؟\n\n{3}",
            ["ConfirmBitLockerWarning"] = "تنبيه: تشفير BitLocker مفعّل على ويندوز. تأكد من حفظ مفتاح الاسترداد (Recovery Key) قبل تعديل مدخلات UEFI.",
            ["ConfirmBootTitle"] = "تأكيد إعادة التشغيل",
            ["ConfirmBootBody"] = "هل تريد ضبط الإقلاع القادم لمرة واحدة إلى:\n\u2068{0}\u2069\n\nوإعادة التشغيل الآن؟",
            ["BootFailedTitle"] = "خطأ في الإقلاع",
            ["BootFailedBody"] = "تعذر تبديل نظام الإقلاع:\n{0}",
            ["SettingsWindowTitle"] = "BootToOS — الإعدادات والتوافق",
            ["TabSettings"] = "الإعدادات",
            ["TabDiagnostics"] = "فحص التوافق والاسترداد",
            ["LanguageLabel"] = "لغة الواجهة",
            ["LangAuto"] = "تلقائي (حسب لغة النظام)",
            ["LangEnglish"] = "English",
            ["LangArabic"] = "العربية",
            ["LockScreenSection"] = "التبديل السريع من شاشة القفل (Winlogon)",
            ["EnableLockScreenLabel"] = "تفعيل خدمة الإقلاع من شاشة القفل (معطّلة افتراضياً)",
            ["EnableLockScreenWarning"] = "تنبيه أمني: هذه الميزة تسمح بإعادة التشغيل لنظام آخر من شاشة القفل. يجب وضع رمز PIN خاص بـ BootToOS، ولا يمكن من شاشة القفل اختيار إلا الأنظمة المسجلة مسبقاً في UEFI.",
            ["PinRequiredLabel"] = "رمز PIN لـ BootToOS (إجباري لشاشة القفل)",
            ["PinReuseWarning"] = "استخدم رمزاً جديداً من 6 خانات على الأقل. لا تستخدم كلمة سر ويندوز أو PIN ويندوز أو رمز البطاقة البنكية.",
            ["PinPlaceholder"] = "أدخل الرمز (6 إلى 64 حرفاً/رقماً)",
            ["PinConfigured"] = "حالة الرمز: مضبوط",
            ["PinNotConfigured"] = "حالة الرمز: غير مضبوط",
            ["SetPinButton"] = "تعيين / تحديث الرمز",
            ["ClearPinButton"] = "إزالة الرمز",
            ["PinTooShort"] = "يجب أن يكون طول الرمز بين 6 و64 خانة.",
            ["PinUpdated"] = "تم حفظ رمز شاشة القفل وتشفيره بنجاح.",
            ["PinCleared"] = "تمت إزالة رمز شاشة القفل.",
            ["PinClearedLockOff"] = "تمت إزالة رمز شاشة القفل. ميزة شاشة القفل تحتاج إلى رمز، لذلك أُلغي تفعيلها. اضغط حفظ لتطبيق التغيير.",
            ["LockScreenNeedsPin"] = "ضع رمز PIN لـ BootToOS قبل تفعيل ميزة شاشة القفل.",
            ["ShowAppsLabel"] = "عرض تحذير التطبيقات المفتوحة على شاشة القفل بعد إدخال الرمز (معطّل افتراضياً للخصوصية)",
            ["ForceCloseLabel"] = "السماح بالإغلاق القسري (/f) للتطبيقات المفتوحة من شاشة القفل",
            ["HotkeyLabel"] = "اختصار شاشة القفل",
            ["HotkeyHint"] = "اضغط داخل المربع ثم اضغط الاختصار المطلوب (يجب وجود Ctrl أو Alt أو Shift مع مفتاح).",
            ["TimeoutLabel"] = "مهلة إغلاق نافذة شاشة القفل (بالثواني)",
            ["PinnedOsLabel"] = "النظام الافتراضي المثبّت (لاختصار --boot-pinned)",
            ["NoPinnedOs"] = "بدون تحديد (اسأل دائماً)",
            ["SaveSettings"] = "حفظ وتطبيق",
            ["SettingsSaved"] = "تم حفظ الإعدادات وتطبيقها بنجاح.",
            ["SettingsSaveError"] = "فشل حفظ الإعدادات:\n{0}",
            ["ErrorUnknownLoaderPartition"] = "تعذّر على BootToOS معرفة قسم EFI الذي يوجد عليه هذا المحمّل، لذلك لم يُنشئ له مدخل إقلاع (قد يشير إلى القرص الخطأ).",
            ["ServiceSetupFailed"] = "تم حفظ الإعدادات، لكن تعذّر تجهيز خدمة شاشة القفل، لذلك بقيت ميزة شاشة القفل معطّلة:\n{0}",
            ["ErrorUnsafeSourceFolder"] = "لتفعيل ميزة شاشة القفل، ثبّت BootToOS بملف التثبيت أولاً. تشغيله من مجلد مثل التنزيلات غير آمن لخدمة تعمل بصلاحيات SYSTEM: {0}",
            ["DiagRunButton"] = "إعادة فحص التوافق",
            ["DiagCleanCreated"] = "حذف المدخلات التي أنشأها BootToOS",
            ["DiagCleanConfirm"] = "هل تريد حذف {0} مدخل/مدخلات UEFI أنشأها BootToOS؟ (لن يتم المساس بمدخل ويندوز.)",
            ["DiagCleanDone"] = "تم التنظيف. عدد المدخلات المحذوفة: {0}.",
            ["DiagNoCreated"] = "لا توجد حالياً مدخلات UEFI مسجّلة أنشأها BootToOS.",
            ["FeedbackSection"] = "الملاحظات والإبلاغ عن المشاكل",
            ["FeedbackHint"] = "وجدت خطأ أو عندك فكرة؟ يُفتح البلاغ في المتصفح مع معلومات جهازك معبّأة تلقائياً (بدون أسماء مستخدمين أو محتوى ملفات). المشاكل الأمنية تُرسل بشكل خاص.",
            ["ReportBugButton"] = "الإبلاغ عن مشكلة",
            ["ReportSecurityButton"] = "الإبلاغ عن ثغرة أمنية",
            ["ReportOpenFailed"] = "تعذر فتح المتصفح. يرجى زيارة:\n{0}",
            ["DiagFirmware"] = "نوع الإقلاع (Firmware)",
            ["DiagArch"] = "المعمارية",
            ["DiagSecureBoot"] = "الإقلاع الآمن (Secure Boot)",
            ["DiagBitLocker"] = "تشفير BitLocker",
            ["DiagFastStartup"] = "التشغيل السريع (Fast Startup)",
            ["DiagService"] = "خدمة شاشة القفل",
            ["DiagLastAttempt"] = "آخر محاولة إقلاع",
            ["DiagEspCount"] = "أقسام EFI الثابتة المكتشفة",
            ["StateEnabled"] = "مفعّل",
            ["StateDisabled"] = "معطّل",
            ["StateUnknown"] = "غير معروف",
            ["StateServiceRunning"] = "مثبّتة وتعمل",
            ["StateServiceStopped"] = "مثبّتة (متوقفة)",
            ["StateServiceNotInstalled"] = "غير مثبّتة",
            ["LockTitle"] = "BootToOS — تبديل النظام من شاشة القفل",
            ["LockSubtitle"] = "اختر النظام المطلوب إعادة التشغيل إليه لمرة واحدة.",
            ["LockPinPrompt"] = "أدخل رمز BootToOS لفتح التبديل:",
            ["LockUnlockButton"] = "فتح",
            ["LockPinInvalid"] = "الرمز غير صحيح.",
            ["LockLockoutMsg"] = "محاولات خاطئة متكررة. تم القفل لمدة {0} ثانية.",
            ["LockPrivacyNotice"] = "تنبيه جلسة: قد توجد جلسة مفتوحة. إعادة التشغيل من شاشة القفل قد تغلق أعمالاً غير محفوظة.",
            ["LockAppsWarningTitle"] = "تحذير: تم رصد {0} تطبيق/تطبيقات مفتوحة في جلسة نشطة!",
            ["LockAppsPreview"] = "معاينة التطبيقات المفتوحة ({0})",
            ["LockHideApps"] = "إخفاء القائمة ({0})",
            ["LockConfirmBoot"] = "إعادة التشغيل للنظام المحدد",
            ["LockCancelCountdown"] = "إلغاء ({0} ث)",
            ["LockNoOs"] = "لا يوجد نظام آخر مسجل في UEFI. سجّله مرة واحدة من برنامج BootToOS بعد تسجيل الدخول إلى ويندوز.",
            ["LockPinMissing"] = "لم يتم وضع رمز PIN لـ BootToOS، لذلك يبقى التبديل من شاشة القفل مقفلاً. سجّل الدخول إلى ويندوز وضع رمزاً من إعدادات BootToOS.",
            ["LockPinUnreadable"] = "تعذّرت قراءة رمز PIN لـ BootToOS، لذلك يبقى التبديل من شاشة القفل مقفلاً. سجّل الدخول إلى ويندوز وأعد وضع الرمز من إعدادات BootToOS.",
            ["ServiceDisplayName"] = "BootToOS Lock-Screen Service",
            ["ServiceDescription"] = "يتيح تبديل نظام الإقلاع عبر UEFI من شاشة قفل ويندوز عند تفعيله من الإعدادات.",
            ["ErrorLegacyBios"] = "الجهاز يعمل بوضع Legacy BIOS. يتطلب BootToOS وضع UEFI.",
            ["ErrorInvalidGuid"] = "معرّف مدخل UEFI غير صالح.",
            ["ErrorUefiBootSet"] = "فشل ضبط تسلسل الإقلاع في UEFI.",
            ["ErrorNotElevated"] = "مطلوب تشغيل البرنامج بصلاحيات المسؤول.",
            ["ErrorRebootFailed"] = "تم ضبط نظام الإقلاع القادم، لكن تعذّر إعادة تشغيل ويندوز تلقائياً. أعد التشغيل يدوياً للإقلاع إليه.",
            ["ErrorRebootFailedCode"] = "تم ضبط نظام الإقلاع القادم، لكن ويندوز رفض إعادة التشغيل (الخطأ {0}). أعد التشغيل يدوياً للإقلاع إليه.",
            ["ErrorUnsafeInstallPath"] = "تم رفض تثبيت الخدمة من مسار غير محمي أو قابل للتعديل من المستخدمين العاديين: {0}"
        };
    }
}
