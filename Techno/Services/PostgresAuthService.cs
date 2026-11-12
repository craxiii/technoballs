using System;
using System.Configuration;
using System.Threading.Tasks;
using Npgsql;
using Techno.Models;

namespace Techno.Services
{
    public class PostgresAuthService
    {
        private readonly string _connectionString;

        public PostgresAuthService()
        {
            _connectionString = ConfigurationManager.ConnectionStrings["PostgresDb"]?.ConnectionString
                ?? "Host=localhost;Port=5432;Database=techno_db;Username=postgres;Password=supercraxi;Timeout=15;";
        }

        public async Task<(bool Success, UserProfile? User, string ErrorMessage)> AuthenticateUserAsync(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                return (false, null, "Please enter both username and password.");
            }

            const string query = @"
                SELECT id, username, password_hash, full_name, position, role, avatar_url, COALESCE(is_active, true)
                FROM users
                WHERE LOWER(username) = LOWER(@username);";

            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                using var cmd = new NpgsqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@username", username.Trim());

                using var reader = await cmd.ExecuteReaderAsync();

                if (!await reader.ReadAsync())
                {
                    return (false, null, "Invalid username or password.");
                }

                bool isActive = reader.GetBoolean(7);
                if (!isActive)
                {
                    return (false, null, "Account has been deactivated.");
                }

                string storedPassword = reader.GetString(2);

                if (password != storedPassword)
                {
                    return (false, null, "Invalid username or password.");
                }

                var user = new UserProfile
                {
                    Id = reader.GetInt32(0),
                    Username = reader.GetString(1),
                    Password = storedPassword,
                    Name = reader.GetString(3),
                    Position = reader.IsDBNull(4) ? "Manager" : reader.GetString(4),
                    Role = reader.IsDBNull(5) ? "Admin" : reader.GetString(5),
                    AvatarUrl = reader.IsDBNull(6) ? null : reader.GetString(6)
                };

                return (true, user, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, null, $"Database Connection Error: {ex.Message}");
            }
        }

        public async Task<bool> UpdatePasswordAsync(int userId, string newPassword)
        {
            const string query = "UPDATE users SET password_hash = @password WHERE id = @userId;";

            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                using var cmd = new NpgsqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@password", newPassword);
                cmd.Parameters.AddWithValue("@userId", userId);

                return await cmd.ExecuteNonQueryAsync() > 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[UpdatePassword Error]: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> UpdateUsernameAsync(int userId, string newUsername)
        {
            const string query = "UPDATE users SET username = @username WHERE id = @userId;";

            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                using var cmd = new NpgsqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@username", newUsername.Trim());
                cmd.Parameters.AddWithValue("@userId", userId);

                return await cmd.ExecuteNonQueryAsync() > 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[UpdateUsername Error]: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> UpdateProfilePictureAsync(int userId, string avatarUrlOrBase64)
        {
            const string query = "UPDATE users SET avatar_url = @avatarUrl WHERE id = @userId;";

            try
            {
                using var conn = new NpgsqlConnection(_connectionString);
                await conn.OpenAsync();

                using var cmd = new NpgsqlCommand(query, conn);
                cmd.Parameters.AddWithValue("@avatarUrl", avatarUrlOrBase64);
                cmd.Parameters.AddWithValue("@userId", userId);

                return await cmd.ExecuteNonQueryAsync() > 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[UpdateProfilePicture Error]: {ex.Message}");
                return false;
            }
        }
    }
}