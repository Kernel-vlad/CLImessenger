using CliMessenger.V2;
using Microsoft.EntityFrameworkCore;

namespace CliMessenger.Relay.Data;

public sealed class MessengerDbContext : DbContext
{
    public MessengerDbContext(DbContextOptions<MessengerDbContext> options) : base(options)
    {
    }

    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<UserSessionEntity> UserSessions => Set<UserSessionEntity>();
    public DbSet<ConversationEntity> Conversations => Set<ConversationEntity>();
    public DbSet<ConversationMemberEntity> ConversationMembers => Set<ConversationMemberEntity>();
    public DbSet<MessageEntity> Messages => Set<MessageEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserEntity>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Username).HasMaxLength(V2Constants.MaxUsernameLength).IsRequired();
            entity.Property(u => u.DisplayName).HasMaxLength(V2Constants.MaxDisplayNameLength).IsRequired();
            entity.Property(u => u.PasswordHash).HasMaxLength(256).IsRequired();
            entity.HasIndex(u => u.Username).IsUnique();
        });

        modelBuilder.Entity<UserSessionEntity>(entity =>
        {
            entity.ToTable("user_sessions");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.TokenHash).IsRequired();
            entity.Property(s => s.DeviceName).HasMaxLength(80).IsRequired();
            entity.HasIndex(s => s.TokenHash).IsUnique();
            entity.HasOne(s => s.User)
                .WithMany()
                .HasForeignKey(s => s.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ConversationEntity>(entity =>
        {
            entity.ToTable("conversations");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Type).HasMaxLength(16).IsRequired();
            entity.Property(c => c.Title).HasMaxLength(V2Constants.MaxGroupTitleLength).IsRequired();
        });

        modelBuilder.Entity<ConversationMemberEntity>(entity =>
        {
            entity.ToTable("conversation_members");
            entity.HasKey(m => new { m.ConversationId, m.UserId });
            entity.Property(m => m.Role).HasMaxLength(16).IsRequired();
            entity.HasIndex(m => m.UserId);
            entity.HasOne(m => m.Conversation)
                .WithMany(c => c.Members)
                .HasForeignKey(m => m.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(m => m.User)
                .WithMany()
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MessageEntity>(entity =>
        {
            entity.ToTable("messages");
            entity.HasKey(m => m.Id);
            entity.Property(m => m.ClientMessageId).HasMaxLength(V2Constants.MaxClientMessageIdLength).IsRequired();
            entity.Property(m => m.Text).HasMaxLength(V2Constants.MaxMessageLength).IsRequired();
            entity.HasIndex(m => new { m.ConversationId, m.Id });
            entity.HasIndex(m => new { m.ConversationId, m.ClientMessageId }).IsUnique();
            entity.HasOne(m => m.Conversation)
                .WithMany(c => c.Messages)
                .HasForeignKey(m => m.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(m => m.Sender)
                .WithMany()
                .HasForeignKey(m => m.SenderUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
