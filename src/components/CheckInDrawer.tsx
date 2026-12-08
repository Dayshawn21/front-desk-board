import { useEffect, useId, useRef, useState } from 'react'
import {
  type AppointmentPatch,
  type NewPayment,
  VisitChangedError,
} from '../api/schedule'
import { useModalDialog } from '../hooks/useModalDialog'
import { formatCents, visitBilling } from '../lib/billing'
import {
  cancelReasonLabel,
  roleLabel,
  statusStyle,
  typeLabel,
} from '../lib/display'
import { formatDob } from '../lib/dob'
import { canMoveVisit, moveOptions } from '../lib/move'
import { findConflicts } from '../lib/overlap'
import type { OpenSlot } from '../lib/slots'
import { formatTimeRange } from '../lib/time'
import {
  cancelAction,
  flowSteps,
  nextAction,
  noShowAction,
  previousAction,
} from '../lib/workflow'
import { useSession } from '../session/SessionContext'
import { BillingSection } from './BillingSection'
import { CheckInLink } from './CheckInLink'
import { MoveVisit } from './MoveVisit'
import type {
  Appointment,
  AppointmentStatus,
  CancelReason,
  CheckInChecklist,
  ScheduleDay,
} from '../types'

const checklistItems: { key: keyof CheckInChecklist; label: string }[] = [
  { key: 'insuranceVerified', label: 'Insurance verified' },
  { key: 'formsComplete', label: 'Forms complete' },
  { key: 'medicalHistoryReviewed', label: 'Medical history reviewed' },
  { key: 'copayCollected', label: 'Copay collected' },
]

type CheckInDrawerProps = {
  day: ScheduleDay
  appointment: Appointment
  now: string // the demo clock, for "is this visit late?"
  isSaving: boolean
  saveError: string | null
  // Resolves with the saved visit once the schedule has refetched (rejects
  // if it fails; the error itself arrives through saveError).
  onSave: (patch: AppointmentPatch) => Promise<Appointment>
  onDismissSaveError: () => void
  onChangeStatus: (status: AppointmentStatus, reason?: CancelReason) => void
  // Billing, for a checked-out visit. Resolves when saved; rejects if not.
  onRecordPayment: (input: NewPayment) => Promise<void>
  isRecordingPayment: boolean
  paymentError: string | null
  // Moving a visit that hasn't checked in. Resolves when moved; rejects if not.
  onMove: (to: OpenSlot) => Promise<void>
  isMoving: boolean
  moveError: string | null
  // This visit's latest change, with its Undo when allowed. Shown here
  // because the drawer traps Tab and the toast sits outside it.
  lastChange?: {
    key: number
    text: string
    undo?: { label: string; onUndo: () => void }
  } | null
  onClose: () => void
}

const cancelReasons = Object.keys(cancelReasonLabel) as CancelReason[]

// Notes being typed, with what they were based on.
type NotesDraft = { text: string; baseNotes: string; baseVersion: number }

export function CheckInDrawer({
  day,
  appointment,
  now,
  isSaving,
  saveError,
  onSave,
  onDismissSaveError,
  onChangeStatus,
  onRecordPayment,
  isRecordingPayment,
  paymentError,
  onMove,
  isMoving,
  moveError,
  lastChange = null,
  onClose,
}: CheckInDrawerProps) {
  // Notes: the box shows the visit's notes (which refetch when someone else
  // changes them) until you type. Then it holds your draft, with the notes
  // and version you started from, so saving can't overwrite someone else's
  // change made meanwhile. The parent remounts this component (key={id})
  // when a different appointment opens. There is no Save button: a tick
  // saves right away, notes save when you leave the box or close the drawer.
  const [draft, setDraft] = useState<NotesDraft | null>(null)
  // Someone else changed the notes while you typed: their notes, and the
  // version that has them, for Save mine.
  const [theirNotes, setTheirNotes] = useState<{
    notes: string
    version: number
  } | null>(null)
  const notes = draft?.text ?? appointment.notes

  // Checklist: no copy. It shows the server's checklist (which refetches
  // when the patient ticks on their phone in another tab), with only the
  // ticks still being saved laid on top, so a box doesn't flicker back
  // while its save is in flight.
  const [savingTicks, setSavingTicks] = useState<Partial<CheckInChecklist>>({})
  const checklist = { ...appointment.checklist, ...savingTicks }

  const tick = (key: keyof CheckInChecklist, value: boolean) => {
    setSavingTicks((ticks) => ({ ...ticks, [key]: value }))
    // Send only this box: the server merges it, so a box someone else ticked
    // (even one this tab hasn't seen yet) isn't overwritten.
    save({ checklist: { [key]: value } }).finally(() =>
      // The save is done and the schedule has refetched (the mutation waits
      // for that), or it failed: either way, show the server's value again.
      // If the box was clicked again meanwhile, that later save clears it.
      setSavingTicks((ticks) => {
        if (ticks[key] !== value) return ticks
        const rest = { ...ticks }
        delete rest[key]
        return rest
      }),
    )
  }
  const [saveState, setSaveState] = useState<'idle' | 'saving' | 'saved'>(
    'idle',
  )

  const save = (patch: AppointmentPatch) => {
    setSaveState('saving')
    return onSave(patch).then(
      () => setSaveState('saved'),
      () => setSaveState('idle'), // the error shows as saveError below
    )
  }
  // Resolves true once the notes are saved, false if they weren't (the
  // error, or the conflict, shows in the drawer).
  const saveNotes = (
    text: string,
    baseNotes: string,
    version: number,
  ): Promise<boolean> => {
    setSaveState('saving')
    return onSave({ notes: text, version }).then(
      (saved) => {
        setSaveState('saved')
        // Back to showing the visit's notes, unless you typed on meanwhile.
        setDraft((d) =>
          d && d.text !== text
            ? { ...d, baseNotes: text, baseVersion: saved.version }
            : null,
        )
        return true
      },
      (error: unknown) => {
        setSaveState('idle')
        if (!(error instanceof VisitChangedError)) return false // saveError
        const current = error.current
        if (current.notes === baseNotes) {
          // They changed something else (a status, say), not the notes:
          // nothing of theirs to lose, so save yours on top of their change.
          return saveNotes(text, baseNotes, current.version)
        }
        setTheirNotes({ notes: current.notes, version: current.version })
        return false
      },
    )
  }
  // Leaving the box and then closing would otherwise save the same notes
  // twice, so a draft is sent once per change, and closing waits for the
  // save already on its way. A save that fails is forgotten, so leaving the
  // box or closing tries again.
  const sentNotes = useRef<{ text: string; done: Promise<boolean> } | null>(
    null,
  )
  const sendNotes = (text: string, baseNotes: string, version: number) => {
    const sent = { text, done: saveNotes(text, baseNotes, version) }
    sentNotes.current = sent
    void sent.done.then((ok) => {
      if (!ok && sentNotes.current === sent) sentNotes.current = null
    })
    return sent.done
  }
  // Null when there's nothing to save; otherwise whether it saved.
  const saveNotesIfChanged = (): Promise<boolean> | null => {
    // A conflict waits for your choice: your notes aren't saved yet.
    if (theirNotes) return Promise.resolve(false)
    if (!draft || draft.text === draft.baseNotes) return null
    if (draft.text === sentNotes.current?.text) return sentNotes.current.done
    return sendNotes(draft.text, draft.baseNotes, draft.baseVersion)
  }
  const keepMine = () => {
    if (!draft || !theirNotes) return
    setTheirNotes(null)
    setDraft({ ...draft, baseNotes: theirNotes.notes })
    void sendNotes(draft.text, theirNotes.notes, theirNotes.version)
  }
  const useTheirs = () => {
    setTheirNotes(null)
    setDraft(null)
    sentNotes.current = null
    onDismissSaveError()
  }
  // Closing with notes not yet saved saves them first, and the drawer stays
  // open if that fails, so what you typed is still there to try again.
  const mounted = useRef(true)
  useEffect(() => {
    mounted.current = true
    return () => {
      mounted.current = false
    }
  }, [])
  const close = () => {
    const saving = saveNotesIfChanged()
    if (!saving) {
      onClose()
      return
    }
    void saving.then((ok) => {
      // Not if another visit opened meanwhile: this drawer is gone.
      if (ok && mounted.current) onClose()
    })
  }

  const { role, can } = useSession()

  const closeButtonRef = useRef<HTMLButtonElement>(null)
  const statusHeadingRef = useRef<HTMLHeadingElement>(null)
  const lastChangeRef = useRef<HTMLParagraphElement>(null)
  // An Undo of a move that failed (say, someone changed the visit since)
  // says so here: the Move to… panel, which shows other move errors, is shut.
  const [undoingMove, setUndoingMove] = useState(false)

  // Cancelling takes two steps: "Cancel visit…" opens a reason, then confirm.
  const [confirmingCancel, setConfirmingCancel] = useState(false)
  const [cancelReason, setCancelReason] = useState<CancelReason | null>(null)
  const [showReasonError, setShowReasonError] = useState(false)
  const cancelTriggerRef = useRef<HTMLButtonElement>(null)
  const firstReasonRef = useRef<HTMLInputElement>(null)
  const reasonFormRef = useRef<HTMLFormElement>(null)
  const backToCancelTrigger = useRef(false)
  const reasonIds = useId()

  // Opening the reason step moves focus to the first reason; "Keep visit"
  // puts focus back on the button that opened it.
  useEffect(() => {
    if (confirmingCancel) {
      // Show the whole step, buttons included, not just the first reason.
      // (Optional call: jsdom has no scrollIntoView.)
      reasonFormRef.current?.scrollIntoView?.({ block: 'nearest' })
      firstReasonRef.current?.focus({ preventScroll: true })
    } else if (backToCancelTrigger.current) {
      backToCancelTrigger.current = false
      cancelTriggerRef.current?.focus()
    }
  }, [confirmingCancel])

  // Focus in on open, trap Tab, Escape closes, focus back to the card on close.
  const { dialogRef, onKeyDown } = useModalDialog<HTMLDivElement>(
    closeButtonRef,
    close,
  )

  // After a status change the next-step button can disappear (e.g. front desk
  // checks a patient in, but only a provider can seat them). If that drops focus
  // out of the drawer, put it on the status heading, which also reads the new status.
  useEffect(() => {
    if (!dialogRef.current?.contains(document.activeElement)) {
      statusHeadingRef.current?.focus()
    }
  }, [appointment.status, dialogRef])

  // A save can remove the control that had focus (a move out of a
  // double-booking takes Move to… back below the status, say). If focus
  // fell to the page, put it on the line that says what just happened.
  useEffect(() => {
    if (document.activeElement === document.body) {
      ;(lastChangeRef.current ?? statusHeadingRef.current)?.focus()
    }
  })

  const patient = day.patients.find((p) => p.id === appointment.patientId)
  const chair = day.chairs.find((c) => c.id === appointment.chairId)
  const name = patient
    ? `${patient.firstName} ${patient.lastName}`
    : 'Unknown patient'

  const conflictText = (
    findConflicts(day.appointments).get(appointment.id) ?? []
  ).map((otherId) => {
    const other = day.appointments.find((a) => a.id === otherId)
    const otherPatient = day.patients.find((p) => p.id === other?.patientId)
    if (!other || !otherPatient) return 'another appointment'
    return `${otherPatient.firstName} ${otherPatient.lastName} (${typeLabel[other.type]}, ${formatTimeRange(other.start, other.end)})`
  })

  const action = nextAction(appointment.status)
  const canAdvance = action !== null && can(action.permission)
  const canEdit = can('edit-checklist')
  const undo = previousAction(appointment.status)
  const canUndo = undo !== null && can(undo.permission)
  const cancel = cancelAction(appointment.status)
  const canCancel = cancel !== null && can(cancel.permission)
  const noShow = noShowAction(appointment.status, appointment.start, now)
  const canNoShow = noShow !== null && can(noShow.permission)
  const currentStep = flowSteps.indexOf(appointment.status)
  const doubleBooked = conflictText.length > 0

  // The sections that answer this visit's most likely job. The drawer puts
  // them first: Move to… right under a double-booking, billing for a
  // checked-out visit.
  const moveSection = canMoveVisit(appointment.status) && can('move') && (
    <MoveVisit
      options={moveOptions(day, appointment, now)}
      chairs={day.chairs}
      provider={chair?.provider}
      isSaving={isMoving}
      onMove={(to) => {
        setUndoingMove(false)
        return onMove(to)
      }}
      saveError={undoingMove ? null : moveError}
    />
  )
  const billing =
    appointment.status === 'completed' ? visitBilling(day, appointment) : null
  // A part payment ticks Copay collected; say what's still owed beside it,
  // so the checklist and the balance don't seem to disagree.
  const copayStillDue =
    billing && checklist.copayCollected && billing.balanceCents > 0
      ? `${formatCents(billing.balanceCents)} still due`
      : null
  const copayHintId = `${reasonIds}-copay-due`
  const billingSection = billing && (
    <BillingSection
      billing={billing}
      planName={patient?.insurance ? patient.insuranceProvider : null}
      canRecord={can('record-payment')}
      isSaving={isRecordingPayment}
      onRecord={onRecordPayment}
      saveError={paymentError}
    />
  )
  const doneCount = checklistItems.filter((item) => checklist[item.key]).length

  return (
    <div className="fixed inset-0 z-40">
      <div
        aria-hidden="true"
        className="absolute inset-0 bg-slate-900/40 dark:bg-black/60"
        onClick={close}
      />

      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby="checkin-title"
        onKeyDown={onKeyDown}
        className="absolute inset-y-0 right-0 flex w-full max-w-md flex-col gap-5 overflow-y-auto bg-white p-6 shadow-xl"
      >
        <div className="flex items-start gap-3">
          <div className="flex flex-1 flex-col gap-1">
            <h2 id="checkin-title" className="text-xl font-semibold">
              {name}
            </h2>
            {patient && (
              <p className="text-sm font-medium text-slate-800 tabular-nums">
                {formatDob(patient.dateOfBirth, day.date)}
              </p>
            )}
            <p className="text-sm text-slate-700">
              {typeLabel[appointment.type]} · {chair?.name ?? 'Unknown chair'} ·{' '}
              {formatTimeRange(appointment.start, appointment.end)}
            </p>
          </div>
          <button
            ref={closeButtonRef}
            type="button"
            aria-label="Close check-in"
            onClick={close}
            className="grid size-11 place-items-center rounded-lg border border-slate-300 text-slate-700 hover:bg-slate-50"
          >
            <svg
              width="18"
              height="18"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
              aria-hidden="true"
            >
              <path d="M18 6 6 18" />
              <path d="m6 6 12 12" />
            </svg>
          </button>
        </div>

        {doubleBooked && (
          <div className="rounded-lg border border-red-200 bg-red-50 p-3 text-sm text-red-800">
            Overlaps {conflictText.join(' and ')} in{' '}
            {chair?.name ?? 'this chair'}.
          </div>
        )}
        {/* The fix, right under the problem. */}
        {doubleBooked && moveSection}

        <section
          aria-labelledby="status-heading"
          className="flex flex-col gap-3"
        >
          <h3
            ref={statusHeadingRef}
            id="status-heading"
            tabIndex={-1}
            className="text-sm font-semibold"
          >
            Status: {statusStyle[appointment.status].label}
          </h3>
          <ol className="grid grid-cols-5 gap-1">
            {flowSteps.map((step, i) => (
              <li
                key={step}
                aria-current={i === currentStep ? 'step' : undefined}
                className={`flex flex-col gap-1.5 text-xs ${i === currentStep ? 'font-semibold text-slate-900' : i < currentStep ? 'text-slate-700' : 'text-slate-500'}`}
              >
                <span
                  aria-hidden="true"
                  className={`h-1 rounded-full ${i < currentStep ? 'bg-teal-700' : i === currentStep ? 'bg-amber-500' : 'bg-slate-200'}`}
                />
                {statusStyle[step].label}
              </li>
            ))}
          </ol>
          {action && !canAdvance && (
            <p className="text-sm text-slate-700">
              Next step: {action.label}. Not available to {roleLabel[role]}.
            </p>
          )}
          {(canAdvance || canUndo || (noShow && canNoShow)) && (
            <div className="flex flex-wrap gap-2">
              {action && canAdvance && (
                <button
                  type="button"
                  // aria-disabled (not disabled) so the button keeps keyboard focus while saving
                  aria-disabled={isSaving}
                  onClick={() => {
                    if (!isSaving) onChangeStatus(action.status)
                  }}
                  className="h-11 rounded-lg bg-teal-700 px-4 text-sm font-semibold text-white hover:bg-teal-800 aria-disabled:opacity-60"
                >
                  {isSaving ? 'Saving…' : action.label}
                </button>
              )}
              {/* Late: not coming is as likely as checking in, so the two
                  sit side by side. */}
              {noShow && canNoShow && (
                <button
                  type="button"
                  aria-disabled={isSaving}
                  onClick={() => {
                    if (!isSaving) onChangeStatus(noShow.status)
                  }}
                  className="h-11 rounded-lg border border-rose-300 px-4 text-sm font-semibold text-rose-800 hover:bg-rose-50 aria-disabled:opacity-60"
                >
                  {noShow.label}
                </button>
              )}
              {undo && canUndo && (
                <button
                  type="button"
                  aria-disabled={isSaving}
                  onClick={() => {
                    if (!isSaving) onChangeStatus(undo.status)
                  }}
                  className="h-11 rounded-lg border border-slate-300 px-4 text-sm font-semibold text-slate-800 hover:bg-slate-50 aria-disabled:opacity-60"
                >
                  {undo.label}
                </button>
              )}
            </div>
          )}
          {lastChange && (
            <div className="flex flex-wrap items-center gap-x-3 gap-y-1 rounded-lg bg-slate-100 py-1 pr-1 pl-3 text-sm text-slate-800">
              {/* Not a live region: the toast already announced it. */}
              <p
                ref={lastChangeRef}
                tabIndex={-1}
                className="mr-auto py-2 outline-none"
              >
                Last change: {lastChange.text}
              </p>
              {lastChange.undo && (
                <button
                  type="button"
                  aria-label={lastChange.undo.label}
                  onClick={() => {
                    // The button goes away once undone: keep focus here.
                    lastChangeRef.current?.focus()
                    setUndoingMove(true)
                    lastChange.undo?.onUndo()
                  }}
                  className="h-11 rounded-md px-3 font-semibold text-teal-800 underline underline-offset-2 hover:bg-slate-200"
                >
                  Undo
                </button>
              )}
            </div>
          )}
          {undoingMove && moveError && (
            <p
              role="alert"
              className="rounded-lg border border-red-200 bg-red-50 p-3 text-sm text-red-800"
            >
              {moveError}
            </p>
          )}
        </section>

        {billingSection}

        {/* Only while the patient is expected: after that there's nothing to check in. */}
        {(appointment.status === 'scheduled' ||
          appointment.status === 'confirmed') &&
          can('check-in') && (
            <CheckInLink
              practiceId={appointment.practiceId}
              visitId={appointment.id}
            />
          )}

        {!doubleBooked && moveSection}

        <div className="flex flex-col gap-4">
          {!canEdit && (
            <p className="text-sm text-slate-700">
              Read only for {roleLabel[role]}. The front desk updates the
              checklist.
            </p>
          )}
          {/* A disabled fieldset disables every checkbox inside it. */}
          <fieldset disabled={!canEdit} className="flex flex-col gap-1">
            <legend className="mb-2 flex w-full items-baseline justify-between text-sm font-semibold">
              Checklist · {doneCount} of {checklistItems.length}
              {/* Polite: confirms each automatic save without interrupting. */}
              <span
                role="status"
                className="text-xs font-normal text-slate-600"
              >
                {saveState === 'saving'
                  ? 'Saving…'
                  : saveState === 'saved'
                    ? 'Saved'
                    : ''}
              </span>
            </legend>
            {checklistItems.map((item) => (
              <label
                key={item.key}
                className="flex min-h-11 items-center gap-3 rounded-lg bg-slate-50 px-3 text-sm"
              >
                <input
                  type="checkbox"
                  checked={checklist[item.key]}
                  onChange={(e) => tick(item.key, e.target.checked)}
                  aria-describedby={
                    item.key === 'copayCollected' && copayStillDue
                      ? copayHintId
                      : undefined
                  }
                  className="size-4 accent-teal-700"
                />
                {item.label}
                {item.key === 'copayCollected' && copayStillDue && (
                  // Read as the box's description, not part of its name.
                  <span
                    id={copayHintId}
                    aria-hidden="true"
                    className="ml-auto text-xs font-medium text-amber-800"
                  >
                    {copayStillDue}
                  </span>
                )}
              </label>
            ))}
          </fieldset>

          <div className="flex flex-col gap-1.5">
            <label htmlFor="checkin-notes" className="text-sm font-semibold">
              Front desk notes
            </label>
            <textarea
              id="checkin-notes"
              rows={3}
              value={notes}
              readOnly={!canEdit}
              aria-describedby={
                theirNotes ? 'checkin-notes-conflict' : undefined
              }
              onChange={(e) => {
                const text = e.target.value
                setDraft((d) => ({
                  text,
                  baseNotes: d?.baseNotes ?? appointment.notes,
                  baseVersion: d?.baseVersion ?? appointment.version,
                }))
              }}
              onBlur={() => void saveNotesIfChanged()}
              className="rounded-lg border border-slate-300 p-2.5 text-sm read-only:bg-slate-50"
            />
            {theirNotes && (
              <div
                role="alert"
                id="checkin-notes-conflict"
                className="flex flex-col gap-2 rounded-lg border border-amber-300 bg-amber-50 p-3 text-sm text-amber-950"
              >
                <p>
                  Someone else changed these notes while you were typing. Yours
                  are still in the box, not saved.
                </p>
                <p>
                  <span className="font-semibold">Their notes:</span>{' '}
                  {theirNotes.notes || '(empty)'}
                </p>
                <div className="flex flex-wrap gap-2">
                  <button
                    type="button"
                    onClick={keepMine}
                    className="h-11 rounded-lg bg-teal-700 px-4 font-medium text-white"
                  >
                    Save mine
                  </button>
                  <button
                    type="button"
                    onClick={useTheirs}
                    className="h-11 rounded-lg border border-slate-300 bg-white px-4 font-medium text-slate-800"
                  >
                    Use theirs
                  </button>
                </div>
              </div>
            )}
          </div>

          {canEdit && (
            <p className="text-xs text-slate-600">
              Changes save automatically.
            </p>
          )}
        </div>

        {/* A notes conflict says so by the notes box instead. */}
        {saveError && !theirNotes && (
          <p
            role="alert"
            className="rounded-lg border border-red-200 bg-red-50 p-3 text-sm text-red-800"
          >
            {saveError}
          </p>
        )}

        {/* Kept apart from the next-step button so it's hard to hit by
            mistake. It can be undone from the drawer or the toast. */}
        {cancel && canCancel && (
          <div className="mt-auto flex flex-col gap-3 border-t border-slate-200 pt-4">
            {confirmingCancel ? (
              <form
                ref={reasonFormRef}
                noValidate
                className="flex flex-col gap-3"
                onSubmit={(e) => {
                  e.preventDefault()
                  if (isSaving) return
                  if (!cancelReason) {
                    setShowReasonError(true)
                    return
                  }
                  setConfirmingCancel(false)
                  onChangeStatus('cancelled', cancelReason)
                }}
              >
                <fieldset
                  aria-describedby={
                    showReasonError && !cancelReason
                      ? `${reasonIds}-error`
                      : undefined
                  }
                  className="flex flex-col gap-1"
                >
                  <legend className="mb-2 text-sm font-semibold">
                    Why is this visit being cancelled?
                  </legend>
                  {cancelReasons.map((reason, i) => (
                    <label
                      key={reason}
                      className="flex min-h-11 items-center gap-3 rounded-lg bg-slate-50 px-3 text-sm"
                    >
                      <input
                        ref={i === 0 ? firstReasonRef : undefined}
                        type="radio"
                        name={`${reasonIds}-reason`}
                        value={reason}
                        checked={cancelReason === reason}
                        onChange={() => setCancelReason(reason)}
                        className="size-4 accent-red-700"
                      />
                      {cancelReasonLabel[reason]}
                    </label>
                  ))}
                </fieldset>
                {showReasonError && !cancelReason && (
                  <p
                    id={`${reasonIds}-error`}
                    className="text-sm font-medium text-red-700"
                  >
                    Choose a reason.
                  </p>
                )}
                <div className="flex flex-wrap gap-2">
                  <button
                    type="submit"
                    aria-disabled={isSaving}
                    className="h-11 rounded-lg bg-red-700 px-4 text-sm font-semibold text-white hover:bg-red-800 aria-disabled:opacity-60"
                  >
                    Cancel visit
                  </button>
                  <button
                    type="button"
                    onClick={() => {
                      backToCancelTrigger.current = true
                      setConfirmingCancel(false)
                      setCancelReason(null)
                      setShowReasonError(false)
                    }}
                    className="h-11 rounded-lg border border-slate-300 px-4 text-sm font-semibold text-slate-800 hover:bg-slate-50"
                  >
                    Keep visit
                  </button>
                </div>
              </form>
            ) : (
              <div className="flex flex-wrap gap-2">
                {cancel && canCancel && (
                  <button
                    ref={cancelTriggerRef}
                    type="button"
                    onClick={() => setConfirmingCancel(true)}
                    className="h-11 rounded-lg border border-red-300 px-4 text-sm font-semibold text-red-700 hover:bg-red-50"
                  >
                    {cancel.label}…
                  </button>
                )}
              </div>
            )}
          </div>
        )}
      </div>
    </div>
  )
}
