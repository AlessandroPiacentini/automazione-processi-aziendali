using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Persistence;

public class CrmDbContext(DbContextOptions<CrmDbContext> options) : DbContext(options)
{
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<EmailTemplate> EmailTemplates => Set<EmailTemplate>();
    public DbSet<SendJob> SendJobs => Set<SendJob>();
    public DbSet<InboundMessage> InboundMessages => Set<InboundMessage>();
    public DbSet<Reminder> Reminders => Set<Reminder>();
    public DbSet<Vertical> Verticals => Set<Vertical>();
    public DbSet<Playbook> Playbooks => Set<Playbook>();
    public DbSet<Azienda> Aziende => Set<Azienda>();
    public DbSet<AgentRun> AgentRuns => Set<AgentRun>();
    public DbSet<AgentDecision> AgentDecisions => Set<AgentDecision>();
    public DbSet<Prediction> Predictions => Set<Prediction>();
    public DbSet<Escalation> Escalations => Set<Escalation>();
    public DbSet<GuardrailState> GuardrailStates => Set<GuardrailState>();
    public DbSet<ForbiddenPhrase> ForbiddenPhrases => Set<ForbiddenPhrase>();
    public DbSet<WorkerHeartbeat> WorkerHeartbeats => Set<WorkerHeartbeat>();
    public DbSet<DomainEmailPattern> DomainEmailPatterns => Set<DomainEmailPattern>();
    public DbSet<EmailVerificationCache> EmailVerificationCaches => Set<EmailVerificationCache>();
    public DbSet<Sequence> Sequences => Set<Sequence>();
    public DbSet<SequenceStep> SequenceSteps => Set<SequenceStep>();
    public DbSet<SequenceEnrollment> SequenceEnrollments => Set<SequenceEnrollment>();
    public DbSet<SourceCandidate> SourceCandidates => Set<SourceCandidate>();
    public DbSet<Dossier> Dossiers => Set<Dossier>();
    public DbSet<MessageTemplateVersion> MessageTemplateVersions => Set<MessageTemplateVersion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CrmDbContext).Assembly);
    }
}
