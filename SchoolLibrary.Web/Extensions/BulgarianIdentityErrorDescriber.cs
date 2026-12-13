using Microsoft.AspNetCore.Identity;

namespace SchoolLibrary.Extensions
{
    /// <summary>
    /// The Identity errors a visitor can see when registering, in the language of the interface.
    /// The user name is the email address, so errors about it speak of the email.
    /// </summary>
    public class BulgarianIdentityErrorDescriber : IdentityErrorDescriber
    {
        public override IdentityError DefaultError() =>
            Error(nameof(DefaultError), "Възникна неочаквана грешка. Опитайте отново.");

        public override IdentityError ConcurrencyFailure() =>
            Error(nameof(ConcurrencyFailure), "Данните са променени междувременно. Опитайте отново.");

        public override IdentityError DuplicateUserName(string userName) =>
            Error(nameof(DuplicateUserName), $"Вече има профил с имейл „{userName}“.");

        public override IdentityError DuplicateEmail(string email) =>
            Error(nameof(DuplicateEmail), $"Вече има профил с имейл „{email}“.");

        public override IdentityError InvalidUserName(string? userName) =>
            Error(nameof(InvalidUserName), $"Имейлът „{userName}“ съдържа непозволени знаци. Ползвайте латински букви и цифри.");

        public override IdentityError InvalidEmail(string? email) =>
            Error(nameof(InvalidEmail), $"Имейлът „{email}“ е невалиден.");

        public override IdentityError PasswordMismatch() =>
            Error(nameof(PasswordMismatch), "Грешна парола.");

        public override IdentityError PasswordTooShort(int length) =>
            Error(nameof(PasswordTooShort), $"Паролата трябва да е поне {length} знака.");

        public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
            Error(nameof(PasswordRequiresUniqueChars), $"Паролата трябва да съдържа поне {uniqueChars} различни знака.");

        public override IdentityError PasswordRequiresNonAlphanumeric() =>
            Error(nameof(PasswordRequiresNonAlphanumeric), "Паролата трябва да съдържа поне един специален знак (например ! или #).");

        public override IdentityError PasswordRequiresDigit() =>
            Error(nameof(PasswordRequiresDigit), "Паролата трябва да съдържа поне една цифра.");

        public override IdentityError PasswordRequiresLower() =>
            Error(nameof(PasswordRequiresLower), "Паролата трябва да съдържа поне една малка латинска буква.");

        public override IdentityError PasswordRequiresUpper() =>
            Error(nameof(PasswordRequiresUpper), "Паролата трябва да съдържа поне една главна латинска буква.");

        private static IdentityError Error(string code, string description) =>
            new() { Code = code, Description = description };
    }
}
