using System;
using System.Linq;
using Vsd.Runtime.Engine.Calendar;
using Vsd.Runtime.Engine.State;
using Vsd.Runtime.Tests.Fakes;

namespace Vsd.Runtime.Tests
{
    public class SlaAndTimerTests
    {
        private readonly Host _host = new Host(Samples.TradeLicense());

        private static DateTime Dubai(int day, int hour, int minute = 0) => new DateTime(2026, 12, day, hour, minute, 0, DateTimeKind.Utc).AddHours(-4);

        private void Submit() =>
            _host.Runtime.StartCase("c1", "tradeLicenseRenewal", null, "applicant-1", Samples.Data(), "submitted", "applicant-1");

        [Fact]
        public void Review_sla_uses_the_working_calendar()
        {
            Submit(); // Monday 10:00 Dubai
            var s = _host.Case("c1");
            var review = s.Slas.Single(x => x.PolicyId == "slaReview");
            Assert.Equal(Dubai(10, 10), review.DueOn); // P3D → Thursday 10:00
            var endToEnd = s.Slas.Single(x => x.PolicyId == "slaEndToEnd");
            Assert.Null(endToEnd.TokenId);
            Assert.Equal(Dubai(21, 10), endToEnd.DueOn); // P10D → two working weeks later
            Assert.Equal(Dubai(9, 10), s.NextTimerDue);  // reviewReminder P2D
        }

        [Fact]
        public void Reminder_warning_and_breach_fire_in_order_and_escalate()
        {
            Submit();
            _host.Clock.UtcNow = Dubai(10, 10, 1);
            var s = _host.Runtime.ProcessDueTimers("c1");

            // reviewReminder (Wed 10:00) and the 75% warning (Wed 12:00) both notify the assignee
            Assert.Equal(2, _host.Gateway.Notifications.Count(n => n.ActionId == "notifyAssigneeReminder" && n.RecipientUserIds.Contains("uOmar")));
            Assert.Single(_host.AuditFor("c1", AuditEvents.SlaWarning));
            Assert.Contains(_host.AuditFor("c1", AuditEvents.SlaBreached), a => a.Contains("slaReview"));

            var item = s.WorkItems.Single(w => w.StepId == "review" && w.State == WorkItemStates.Open);
            Assert.True(item.Escalated);
            Assert.Equal("teamLicensingManagers", item.TeamId);
            Assert.Null(item.AssigneeUserId);
            Assert.True(s.Slas.Single(x => x.PolicyId == "slaReview").Breached);
            Assert.Equal(new[] { "review" }, s.CurrentStepIds); // non-interrupting

            // Timers are idempotent: a second run fires nothing new.
            _host.Runtime.ProcessDueTimers("c1");
            Assert.Single(_host.AuditFor("c1", AuditEvents.SlaBreached));
        }

        [Fact]
        public void Case_sla_pauses_while_information_is_requested()
        {
            Submit();
            _host.Clock.UtcNow = Dubai(7, 12); // 2 working hours used
            _host.Runtime.CompleteStep("c1", "review", "returnForInfo", "Upload contract", "uOmar");
            var paused = _host.Case("c1").Slas.Single(x => x.PolicyId == "slaEndToEnd");
            Assert.True(paused.IsPaused);
            Assert.Equal(120, paused.ConsumedMinutes);

            _host.Clock.UtcNow = Dubai(9, 10); // two days later the applicant resubmits
            var s = _host.Runtime.CompleteStep("c1", "info", "resubmitted", null, "applicant-1");
            var resumed = s.Slas.Single(x => x.PolicyId == "slaEndToEnd");
            Assert.False(resumed.IsPaused);
            var expected = WorkingCalendar.For(Samples.TradeLicense(), "uaeGov").AddWorkingMinutes(Dubai(9, 10), 80 * 60 - 120);
            Assert.Equal(expected, resumed.DueOn);
            Assert.Single(_host.AuditFor("c1", AuditEvents.SlaPaused), a => a.Contains("slaEndToEnd"));
            Assert.Single(_host.AuditFor("c1", AuditEvents.SlaResumed), a => a.Contains("slaEndToEnd"));
        }

        [Fact]
        public void Interrupting_boundary_timer_auto_closes_unanswered_info_requests()
        {
            Submit();
            _host.Runtime.CompleteStep("c1", "review", "returnForInfo", "Upload contract", "uOmar");
            _host.Clock.Advance(TimeSpan.FromDays(13));
            Assert.False(_host.Runtime.ProcessDueTimers("c1").IsClosed);
            _host.Clock.Advance(TimeSpan.FromDays(1));
            var s = _host.Runtime.ProcessDueTimers("c1");
            Assert.True(s.IsClosed);
            Assert.Equal("rejected", s.Result);
            Assert.Contains(_host.Gateway.Notifications, n => n.ActionId == "notifyAutoClosed" && n.ToApplicant);
        }

        [Fact]
        public void Payment_window_expiry_takes_the_failure_outcome()
        {
            Submit();
            var s = _host.Runtime.CompleteStep("c1", "review", "recommend", null, "uOmar");
            _host.Runtime.Decide("c1", s.WorkItems.Single(w => w.StepId == "approve").Id, "approve", null, "uSara");
            _host.Clock.Advance(TimeSpan.FromDays(31));
            s = _host.Runtime.ProcessDueTimers("c1");
            Assert.Equal("paymentFailed", s.Steps["pay"].Outcome);
            Assert.Equal("rejected", s.Result);
        }

        [Fact]
        public void Completing_the_step_stops_its_sla_and_timers()
        {
            Submit();
            var s = _host.Runtime.CompleteStep("c1", "review", "recommend", null, "uOmar");
            Assert.True(s.Slas.Single(x => x.PolicyId == "slaReview").Stopped);
            Assert.DoesNotContain(s.Timers, t => t.State == TimerStates.Pending && t.Ref == "reviewReminder");
            _host.Clock.Advance(TimeSpan.FromDays(10));
            _host.Runtime.ProcessDueTimers("c1");
            Assert.DoesNotContain(_host.Gateway.Notifications, n => n.ActionId == "notifyAssigneeReminder");
        }
    }
}
