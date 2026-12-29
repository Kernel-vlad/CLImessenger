using System.Security.Cryptography;
using System.Text;
using CliMessenger.Relay.Data;
using CliMessenger.V2;
using Microsoft.EntityFrameworkCore;

namespace CliMessenger.Relay.Services;

public sealed record AuthResult(bool Succeeded, AuthResponse? Response, string? Error, int StatusCode = 200);

public sealed class AuthRateLimiter
{
    private const int MaxAttemptsPerMinute = 10;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly object _gate = new();
    private readonly Dictionary<string, Queue<DateTimeOffset>> _attempts = new(StringComparer.Ordinal);

    public bool Allow(string key)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            if (!_attempts.TryGetValue(key, out Queue<DateTimeOffset>? queue))
            {
                queue = new Queue<DateTimeOffset>();
                _attempts[key] = queue;
            }

            while (queue.Count > 0 && now - queue.Peek() >= Window)
            {
                queue.Dequeue();
            }

            if (queue.Count >= MaxAttemptsPerMinute)
            {
                return false;
            }

            queue.Enqueue(now);
            return true;
        }
    }
}

public sealed class AuthService
{
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int Pbkdf2Iterations = 100_000;

    private readonly MessengerDbContext _db;

    public AuthService(MessengerDbContext db)
    {
        _db = db;
    }

    public async Task<AuthResult> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        if (!V2Validators.TryNormalizeUsername(request.Username, out string username, out string userError))
        {
            return new AuthResult(false, null, userError, StatusCodes.Status400BadRequest);
        }

        if (!V2Validators.TryNormalizeDisplayName(request.DisplayName, out string displayName, out string nameError))
        {
            return new AuthResult(false, null, nameError, StatusCodes.Status400BadRequest);
        }

        if (!V2Validators.IsValidPassword(request.Password, out string passError))
        {
            return new AuthResult(false, null, passError, StatusCodes.Status400BadRequest);
        }

        bool exists = await _db.Users.AnyAsync(u => u.Username == username, ct).ConfigureAwait(false);
        if (exists)
        {
            return new AuthResult(false, null, "Username is already taken.", StatusCodes.Status409Conflict);
        }

        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            Username = username,
            DisplayName = displayName,
            PasswordHash = HashPassword(request.Password),
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };

        _db.Users.Add(user);
        AuthResponse response = await CreateSessionAsync(user, request.DeviceName, ct).ConfigureAwait(false);
        return new AuthResult(true, response, null, StatusCodes.Status201Created);
    }

    public async Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        if (!V2Validators.TryNormalizeUsername(request.Username, out string username, out _))
        {
            return new AuthResult(false, null, "Invalid username or password.", StatusCodes.Status401Unauthorized);
        }

        if (string.IsNullOrEmpty(request.Password))
        {
            return new AuthResult(false, null, "Invalid username or password.", StatusCodes.Status401Unauthorized);
        }

        UserEntity? user = await _db.Users.FirstOrDefaultAsync(u => u.Username == username, ct).ConfigureAwait(false);
        if (user is null || !VerifyPassword(request.Password, user.PasswordHash))
        {
            return new AuthResult(false, null, "Invalid username or password.", StatusCodes.Status401Unauthorized);
        }

        AuthResponse response = await CreateSessionAsync(user, request.DeviceName, ct).ConfigureAwait(false);
        return new AuthResult(true, response, null, StatusCodes.Status200OK);
    }

    public async Task<UserEntity?> ValidateTokenAsync(string? rawToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        byte[] tokenHash = HashToken(rawToken);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        UserSessionEntity? session = await _db.UserSessions
            .Include(s => s.User)
            .FirstOrDefaultAsync(s => s.TokenHash == tokenHash && s.RevokedAtUtc == null, ct)
            .ConfigureAwait(false);

        if (session is null || session.ExpiresAtUtc <= now)
        {
            return null;
        }

        return session.User;
    }

    public async Task LogoutAsync(string? rawToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return;
        }

        byte[] tokenHash = HashToken(rawToken);
        UserSessionEntity? session = await _db.UserSessions
            .FirstOrDefaultAsync(s => s.TokenHash == tokenHash && s.RevokedAtUtc == null, ct)
            .ConfigureAwait(false);

        if (session is not null)
        {
            session.RevokedAtUtc = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task<AuthResponse> CreateSessionAsync(UserEntity user, string? deviceName, CancellationToken ct)
    {
        string rawToken = GenerateOpaqueToken();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset expiresAt = now.AddDays(V2Constants.SessionLifetimeDays);

        string safeDevice = string.IsNullOrWhiteSpace(deviceName) ? "unknown" : deviceName.Trim();
        if (safeDevice.Length > 80)
        {
            safeDevice = safeDevice[..80];
        }

        var session = new UserSessionEntity
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = HashToken(rawToken),
            DeviceName = safeDevice,
            CreatedAtUtc = now,
            ExpiresAtUtc = expiresAt,
        };

        _db.UserSessions.Add(session);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        var dto = new UserDto(user.Id, user.Username, user.DisplayName, IsOnline: true);
        return new AuthResponse(dto, rawToken, expiresAt);
    }

    public static string HashPassword(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            Pbkdf2Iterations,
            HashAlgorithmName.SHA256,
            HashSize);
        return $"v1.{Pbkdf2Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public static bool VerifyPassword(string password, string encodedHash)
    {
        string[] parts = encodedHash.Split('.');
        if (parts.Length != 4 || parts[0] != "v1" || !int.TryParse(parts[1], out int iterations))
        {
            return false;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(parts[2]);
            byte[] expected = Convert.FromBase64String(parts[3]);
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password),
                salt,
                iterations,
                HashAlgorithmName.SHA256,
                expected.Length);
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch
        {
            return false;
        }
    }

    private static string GenerateOpaqueToken()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static byte[] HashToken(string rawToken)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes(rawToken.Trim()));
    }
}
