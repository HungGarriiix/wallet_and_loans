namespace yuuka_chan.Types
{
    // An error whose message is safe to show the user as is.
    // Anything else that reaches the global handler gets a generic message instead.
    public class UserFacingException : Exception
    {
        public UserFacingException(string message) : base(message) { }
    }
}
