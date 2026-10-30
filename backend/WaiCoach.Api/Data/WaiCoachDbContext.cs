using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Data;

public class WaiCoachDbContext : DbContext
{
    public WaiCoachDbContext(DbContextOptions<WaiCoachDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<Scenario> Scenarios => Set<Scenario>();
    public DbSet<PracticeSession> PracticeSessions => Set<PracticeSession>();
    public DbSet<ConversationMessage> ConversationMessages => Set<ConversationMessage>();
    public DbSet<Feedback> Feedbacks => Set<Feedback>();
    public DbSet<Enrollment> Enrollments => Set<Enrollment>();
    public DbSet<RoleMaster> Roles => Set<RoleMaster>();
    public DbSet<Persona> Personas => Set<Persona>();
    public DbSet<Rubric> Rubrics => Set<Rubric>();
    public DbSet<MeetingSchedule> MeetingSchedules => Set<MeetingSchedule>();
    public DbSet<KnowledgeBase> KnowledgeBases => Set<KnowledgeBase>();
    public DbSet<KnowledgeDocument> KnowledgeDocuments => Set<KnowledgeDocument>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Email).HasMaxLength(256).IsRequired();
            entity.Property(e => e.Role).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Team).HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.Status).HasMaxLength(50).HasDefaultValue("Active");
            entity.HasIndex(e => e.Email).IsUnique();
        });

        modelBuilder.Entity<RoleMaster>(entity =>
        {
            entity.ToTable("Roles");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(500).HasDefaultValue(string.Empty);
            entity.HasIndex(e => e.Name).IsUnique();
        });

        modelBuilder.Entity<Persona>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(1000).IsRequired();
            entity.Property(e => e.CommunicationStyle).HasMaxLength(500).HasDefaultValue(string.Empty);
            entity.Property(e => e.Gender).HasMaxLength(20).HasDefaultValue("Neutral");
            entity.Property(e => e.VoiceName).HasMaxLength(100);
            entity.HasOne(e => e.Role)
                .WithMany(r => r.Personas)
                .HasForeignKey(e => e.RoleId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Rubric>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(1000).HasDefaultValue(string.Empty);
            entity.Property(e => e.RulesJson).IsRequired();
            entity.HasOne(e => e.Role)
                .WithMany(r => r.Rubrics)
                .HasForeignKey(e => e.RoleId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Scenario>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Role).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(300).IsRequired();
            entity.Property(e => e.Objective).HasMaxLength(1000).IsRequired();
            entity.Property(e => e.Difficulty).HasMaxLength(50).IsRequired();
            entity.Property(e => e.PersonaName).HasMaxLength(200).IsRequired();
            entity.Property(e => e.PersonaRole).HasMaxLength(200).IsRequired();
            entity.Property(e => e.PersonaDescription).HasMaxLength(1000).IsRequired();
            entity.Property(e => e.SystemPrompt).IsRequired();
            entity.Property(e => e.GoldenRules).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(50).HasDefaultValue("Active");
            entity.Property(e => e.CommunicationStyle).HasMaxLength(500).HasDefaultValue(string.Empty);
            entity.Property(e => e.PersonaGender).HasMaxLength(20).HasDefaultValue("Neutral");
            entity.Property(e => e.VoiceName).HasMaxLength(100);
            entity.HasOne(e => e.Persona)
                .WithMany()
                .HasForeignKey(e => e.PersonaId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(e => e.Rubric)
                .WithMany()
                .HasForeignKey(e => e.RubricId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(e => e.KnowledgeBase)
                .WithMany(k => k.Scenarios)
                .HasForeignKey(e => e.KnowledgeBaseId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<KnowledgeBase>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(1000).HasDefaultValue(string.Empty);
            entity.HasMany(e => e.Documents)
                .WithOne(d => d.KnowledgeBase)
                .HasForeignKey(d => d.KnowledgeBaseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<KnowledgeDocument>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.FileName).HasMaxLength(260).IsRequired();
            entity.Property(e => e.ContentType).HasMaxLength(100).HasDefaultValue(string.Empty);
            entity.Property(e => e.Status).HasMaxLength(50).HasDefaultValue("Pending");
            entity.Property(e => e.ErrorMessage).HasMaxLength(1000);
        });

        modelBuilder.Entity<PracticeSession>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Status).HasMaxLength(50).IsRequired();
            entity.HasOne(e => e.User)
                .WithMany(u => u.PracticeSessions)
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Scenario)
                .WithMany(s => s.PracticeSessions)
                .HasForeignKey(e => e.ScenarioId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Feedback)
                .WithOne(f => f.Session)
                .HasForeignKey<Feedback>(f => f.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MeetingSchedule>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(50).IsRequired();
            entity.Property(e => e.AttendeeEmail).HasMaxLength(256);
            entity.Property(e => e.Agenda).HasMaxLength(4000);
            entity.Property(e => e.CalendarEventId).HasMaxLength(500);
            entity.Property(e => e.OrganizerEmail).HasMaxLength(256);
            entity.Property(e => e.JoinUrl).HasMaxLength(2000);
            entity.Property(e => e.OnlineMeetingId).HasMaxLength(500);
            entity.Property(e => e.AcsCallConnectionId).HasMaxLength(200);
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.Scenario)
                .WithMany()
                .HasForeignKey(e => e.ScenarioId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.PracticeSession)
                .WithMany()
                .HasForeignKey(e => e.SessionId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ConversationMessage>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SenderType).HasMaxLength(50).IsRequired();
            entity.Property(e => e.Message).IsRequired();
            entity.HasOne(e => e.Session)
                .WithMany(s => s.Messages)
                .HasForeignKey(e => e.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Feedback>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.CustomerSentiment).HasMaxLength(50).IsRequired();
            entity.Property(e => e.Strengths).IsRequired();
            entity.Property(e => e.Improvements).IsRequired();
            entity.Property(e => e.GoldenRulesResult).IsRequired();
        });

        modelBuilder.Entity<Enrollment>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Status).HasMaxLength(50).IsRequired();
            entity.HasIndex(e => new { e.UserId, e.ScenarioId }).IsUnique();
            entity.HasOne(e => e.User)
                .WithMany(u => u.Enrollments)
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.Scenario)
                .WithMany(s => s.Enrollments)
                .HasForeignKey(e => e.ScenarioId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        SeedData(modelBuilder);
    }

    private static void SeedData(ModelBuilder modelBuilder)
    {
        var userId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var user2Id = Guid.Parse("11111111-1111-1111-1111-111111111112");
        var scenarioId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var enrollmentId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var roleId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var personaId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var rubricId = Guid.Parse("66666666-6666-6666-6666-666666666666");

        modelBuilder.Entity<RoleMaster>().HasData(new RoleMaster
        {
            Id = roleId,
            Name = "Project Manager",
            Description = "Leads customer engagements and project kickoffs.",
            IsActive = true
        });

        modelBuilder.Entity<Persona>().HasData(new Persona
        {
            Id = personaId,
            Name = "John Smith",
            Title = "VP of Technology",
            Description = "Supportive, professional, and patient. Cautiously optimistic after a poor prior vendor experience.",
            CommunicationStyle = "Supportive, professional, patient",
            Gender = "Male",
            VoiceName = "en-US-GuyNeural",
            RoleId = roleId,
            IsActive = true
        });

        var goldenRules = JsonSerializer.Serialize(new[]
        {
            "Listen before pitching.",
            "Translate the delivery model into business language.",
            "Confirm next steps."
        });

        modelBuilder.Entity<Rubric>().HasData(new Rubric
        {
            Id = rubricId,
            Name = "Project Kickoff Golden Rules",
            Description = "Default scoring rubric for Project Manager kickoff scenarios.",
            RulesJson = goldenRules,
            RoleId = roleId,
            IsActive = true
        });

        modelBuilder.Entity<User>().HasData(
            new User
            {
                Id = userId,
                Name = "Alex Morgan",
                Email = "alex.morgan@example.com",
                Role = "Project Manager",
                Team = "Delivery",
                Status = "Active"
            },
            new User
            {
                Id = user2Id,
                Name = "Jordan Lee",
                Email = "jordan.lee@example.com",
                Role = "Project Manager",
                Team = "Delivery",
                Status = "Active"
            });

        var systemPrompt =
            """
            You are a fictional customer participating in a professional communication role-play.

            Stay completely in character.
            Do not provide coaching.
            Do not score the employee.
            Do not explain the Golden Rules.
            Respond only as the customer.
            Ask realistic follow-up questions.
            React to the employee's answers.
            The difficulty is Green, so remain supportive and patient.

            Your identity:
            - Name: John Smith
            - Role: VP of Technology
            - Company: a fictional mid-size technology company
            - Personality: Supportive, professional, patient

            Scenario context:
            This is a Project Kickoff conversation. The employee is a Project Manager opening a new engagement.
            You had a poor experience with a previous vendor, so you are cautiously optimistic but want reassurance.
            Focus on first impressions and trust building.
            Keep replies concise (2-5 sentences) and conversational.
            """;

        modelBuilder.Entity<Scenario>().HasData(new Scenario
        {
            Id = scenarioId,
            Role = "Project Manager",
            Name = "Project Kickoff — First Impressions & Trust Building",
            Objective = "Open a new engagement, address a customer's past-vendor concerns, and establish a credible tone.",
            Difficulty = "Green",
            PersonaName = "John Smith",
            PersonaRole = "VP of Technology",
            PersonaDescription = "Supportive, professional, and patient. Cautiously optimistic after a poor prior vendor experience.",
            SystemPrompt = systemPrompt.Trim(),
            GoldenRules = goldenRules,
            DurationMinutes = 20,
            Status = "Active",
            CommunicationStyle = "Supportive, professional, patient",
            PersonaGender = "Male",
            VoiceName = "en-US-GuyNeural",
            PersonaId = personaId,
            RubricId = rubricId
        });

        modelBuilder.Entity<Enrollment>().HasData(new Enrollment
        {
            Id = enrollmentId,
            UserId = userId,
            ScenarioId = scenarioId,
            Status = "Enrolled",
            EnrolledAt = new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc)
        });
    }
}

