Feature: GridCraft CSV formula evaluation and Excel export
  GridCraft loads CSV files, evaluates spreadsheet formulas, and exports standards-compliant .xlsx workbooks.

  Scenario: Loading q1_sales.csv, calculating formulas, and exporting q1_sales.xlsx
    Given a CSV file "q1_sales.csv" with rows:
      | Item    | Qty | Price |
      | Widget  | 4   | 25    |
      | Gadget  | 3   | 40    |
    When I set cell "D1" to "Total"
    And I set cell "D2" to "=B2*C2"
    And I set cell "D3" to "=B3*C3"
    And I set cell "D4" to "=SUM(D2:D3)"
    Then cell "D2" evaluates to 100
    And cell "D3" evaluates to 120
    And cell "D4" evaluates to 220
    When I export the workbook to "q1_sales.xlsx"
    Then the exported xlsx archive contains worksheet formulas "B2*C2" and "SUM(D2:D3)" with cached values "100" and "220"
