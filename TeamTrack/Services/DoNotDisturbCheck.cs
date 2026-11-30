namespace TeamTrack.Services
{
    /// <summary>
    /// Answers "may this address be emailed?" for marketing mail. An address on the Marketing "Do Not Disturb" list is blocked.
    /// Not registered when the Marketing feature is off, so users of it take it as optional.
    /// </summary>
    public interface IDoNotDisturbCheck
    {
        Task<bool> IsBlockedAsync(string? email);
    }
}
