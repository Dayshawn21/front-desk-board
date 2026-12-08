import * as mock from './patientPortal'
import * as server from './patientServer'
import { fetchPractices as fetchMockPractices } from './schedule'
import { checkSignInGate as checkMockSignInGate } from './signInGate'

// Where the patient pages' data comes from (docs/specs/patient-auth-server.md):
//
// - VITE_API_URL set: the C# API in backend/. It checks passwords, keeps the
//   sessions, reset links and rate limits, and decides whose visits come
//   back. Nothing goes through localStorage.
// - Not set (the main demo, the tests): the in-browser mock, a model of that
//   server on made-up data only, NOT security (docs/WHAT-IS-MOCKED.md).
//
// Both sides have the same functions and throw the same errors, like
// staffApi.ts for the staff board.
export const patientUsesServer = Boolean(import.meta.env.VITE_API_URL)

const api = patientUsesServer
  ? {
      patientSignIn: server.patientSignIn,
      patientSignUp: server.patientSignUp,
      patientSignOut: server.patientSignOut,
      fetchMyAccount: server.fetchMyAccount,
      fetchOpenTimes: server.fetchOpenTimes,
      bookMyVisit: server.bookMyVisit,
      checkInMyVisit: server.checkInMyVisit,
      requestPasswordReset: server.requestPasswordReset,
      fetchDemoInbox: server.fetchDemoInbox,
      resetPassword: server.resetPassword,
      changeMyPassword: server.changeMyPassword,
      fetchPatientPractices: server.fetchPatientPractices,
      // The API limits tries per IP itself, in the same request as the
      // password check, so there's nothing to ask first.
      checkSignInGate: async () => {},
    }
  : {
      patientSignIn: mock.patientSignIn,
      patientSignUp: mock.patientSignUp,
      patientSignOut: mock.patientSignOut,
      fetchMyAccount: mock.fetchMyAccount,
      fetchOpenTimes: mock.fetchOpenTimes,
      bookMyVisit: mock.bookMyVisit,
      checkInMyVisit: mock.checkInMyVisit,
      requestPasswordReset: mock.requestPasswordReset,
      fetchDemoInbox: mock.fetchDemoInbox,
      resetPassword: mock.resetPassword,
      changeMyPassword: mock.changeMyPassword,
      fetchPatientPractices: fetchMockPractices,
      // The Vercel route's per-IP count (server/signInGate.ts).
      checkSignInGate: checkMockSignInGate,
    }

export const {
  patientSignIn,
  patientSignUp,
  patientSignOut,
  fetchMyAccount,
  fetchOpenTimes,
  bookMyVisit,
  checkInMyVisit,
  requestPasswordReset,
  fetchDemoInbox,
  resetPassword,
  changeMyPassword,
  fetchPatientPractices,
  checkSignInGate,
} = api

export type {
  MyAccount,
  MyBill,
  MyBooking,
  MyCheckIn,
  MyVisit,
  NewPatientAccount,
  OpenTimes,
} from './patientPortal'
