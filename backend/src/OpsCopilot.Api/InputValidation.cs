using System.ComponentModel.DataAnnotations;
using OpsCopilot.Application;

namespace OpsCopilot.Api;

public static class InputValidation
{
    public static Dictionary<string, string[]> Registration(RegisterWorkspace input)
    {
        var errors = Identity(input.Name, input.Email, input.Password);
        if (string.IsNullOrWhiteSpace(input.WorkspaceName) || input.WorkspaceName.Trim().Length is < 2 or > 160)
            errors["workspaceName"] = ["Workspace name must contain 2 to 160 characters."];
        return errors;
    }

    public static Dictionary<string, string[]> Member(AddMember input)
    {
        var errors = Identity(input.Name, input.Email, input.Password);
        if (input.Role is not ("admin" or "manager" or "member"))
            errors["role"] = ["Select admin, manager, or member."];
        return errors;
    }

    private static Dictionary<string, string[]> Identity(string? name, string? email, string? password)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length is < 2 or > 160)
            errors["name"] = ["Name must contain 2 to 160 characters."];
        if (string.IsNullOrWhiteSpace(email) || email.Trim().Length > 320 || !new EmailAddressAttribute().IsValid(email.Trim()))
            errors["email"] = ["Enter a valid email address of at most 320 characters."];
        if (string.IsNullOrEmpty(password) || password.Length < 12)
            errors["password"] = ["Password must contain at least 12 characters."];
        return errors;
    }
}
