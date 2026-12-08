import * as mock from './schedule'
import * as server from './server'

// Where the staff board's data comes from:
//
// - VITE_API_URL set (e.g. http://localhost:5187): the C# API in backend/,
//   where the rules are enforced on the server.
// - Not set (the live demo, the tests): the in-browser mock, so the demo
//   needs no server at all.
//
// Both sides have the same functions and throw the same errors, so nothing
// above this file changes. The patient pages still use the mock either way;
// see backend/README.md.
export const usesServer = Boolean(import.meta.env.VITE_API_URL)

const api = usesServer
  ? {
      fetchPractices: server.fetchPractices,
      fetchSchedule: server.fetchSchedule,
      updateAppointment: server.updateAppointment,
      moveAppointment: server.moveAppointment,
      createAppointment: server.createAppointment,
      recordPayment: server.recordPayment,
      voidPayment: server.voidPayment,
      resetDemoData: server.resetDemoData,
      subscribeToChanges: server.subscribeToChanges,
    }
  : {
      fetchPractices: mock.fetchPractices,
      fetchSchedule: mock.fetchSchedule,
      updateAppointment: mock.updateAppointment,
      moveAppointment: mock.moveAppointment,
      createAppointment: mock.createAppointment,
      recordPayment: mock.recordPayment,
      voidPayment: mock.voidPayment,
      resetDemoData: async () => mock.resetDemoData(),
      subscribeToChanges: mock.subscribeToMockDb,
    }

export const {
  fetchPractices,
  fetchSchedule,
  updateAppointment,
  moveAppointment,
  createAppointment,
  recordPayment,
  voidPayment,
  resetDemoData,
  subscribeToChanges,
} = api

// Who the server should act for. The mock has no sign-in, so it ignores this.
export const setApiUser = server.setApiUser

// Cognito sign-in (src/session/cognito.ts): the access token for each
// request, and who the API says the signed-in person is. Server only.
export const setApiTokenSource = server.setApiTokenSource
export const fetchMe = server.fetchMe
