namespace Atlist.Services;

// PairAsync throws this when pairing doesn't finish: wrong passkey, the caregiver cancelled
// Android's dialog, or pair mode ended. The Pair screen shows Message and offers Try again.
// Anything else PairAsync throws is a bug and stays loud.
public sealed class PairingFailedException(string message) : Exception(message);
